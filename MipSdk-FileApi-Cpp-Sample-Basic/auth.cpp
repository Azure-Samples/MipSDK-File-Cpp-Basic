/**
*
* Copyright (c) Microsoft Corporation.
* All rights reserved.
*
* This code is licensed under the MIT License.
*
* Permission is hereby granted, free of charge, to any person obtaining a copy
* of this software and associated documentation files (the "Software"), to deal
* in the Software without restriction, including without limitation the rights
* to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
* copies of the Software, and to permit persons to whom the Software is
* furnished to do so, subject to the following conditions:
*
* The above copyright notice and this permission notice shall be included in
* all copies or substantial portions of the Software.
*
* THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
* IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
* FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
* AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
* LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
* OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
* THE SOFTWARE.
*
*/

#include "auth.h"

#include <Windows.h>

#include <algorithm>
#include <array>
#include <cstdint>
#include <filesystem>
#include <mutex>
#include <stdexcept>
#include <string>
#include <vector>

#include <coreclr_delegates.h>
#include <hostfxr.h>
#include <nethost.h>

using std::runtime_error;
using std::string;

namespace {
	constexpr uint32_t kAuthRequestVersion = 1;
	constexpr size_t kResultBufferBytes = 64 * 1024;
	constexpr int kHostApiBufferTooSmall = static_cast<int>(0x80008098u);

	struct NativeAuthRequest final {
		uint32_t version;
		uint32_t sizeBytes;

		const uint8_t* username;
		int32_t usernameLengthBytes;
		int32_t usernameReserved;

		const uint8_t* clientId;
		int32_t clientIdLengthBytes;
		int32_t clientIdReserved;

		const uint8_t* authority;
		int32_t authorityLengthBytes;
		int32_t authorityReserved;

		const uint8_t* resource;
		int32_t resourceLengthBytes;
		int32_t resourceReserved;

		const uint8_t* claims;
		int32_t claimsLengthBytes;
		int32_t claimsReserved;

		uint8_t* tokenBuffer;
		int32_t tokenBufferCapacityBytes;
		int32_t tokenBufferReserved;

		uint8_t* errorBuffer;
		int32_t errorBufferCapacityBytes;
		int32_t errorBufferReserved;
	};

	static_assert(
		(sizeof(void*) != 8) || (sizeof(NativeAuthRequest) == 120),
		"NativeAuthRequest layout must match the managed ABI on x64.");
	static_assert(
		(sizeof(void*) != 4) || (sizeof(NativeAuthRequest) == 92),
		"NativeAuthRequest layout must match the managed ABI on x86.");

	std::filesystem::path GetExecutableDirectory() {
		std::vector<wchar_t> path(32768);
		const DWORD length = GetModuleFileNameW(
			nullptr,
			path.data(),
			static_cast<DWORD>(path.size()));
		if (length == 0 || length >= path.size()) {
			throw runtime_error("Unable to locate the native executable directory.");
		}

		return std::filesystem::path(path.data(), path.data() + length).parent_path();
	}

	void* LoadLibraryExport(HMODULE module, const char* name) {
		void* exportAddress = reinterpret_cast<void*>(GetProcAddress(module, name));
		if (exportAddress == nullptr) {
			throw runtime_error("The installed .NET host is missing a required export.");
		}

		return exportAddress;
	}

	class ManagedAuthHost final {
	public:
		ManagedAuthHost() {
			std::vector<wchar_t> hostfxrPath(4096);
			size_t hostfxrPathSize = hostfxrPath.size();
			int pathResult = get_hostfxr_path(
				hostfxrPath.data(),
				&hostfxrPathSize,
				nullptr);
			if (pathResult == kHostApiBufferTooSmall && hostfxrPathSize > hostfxrPath.size()) {
				hostfxrPath.resize(hostfxrPathSize);
				hostfxrPathSize = hostfxrPath.size();
				pathResult = get_hostfxr_path(
					hostfxrPath.data(),
					&hostfxrPathSize,
					nullptr);
			}
			if (pathResult != 0) {
				throw runtime_error("Unable to locate the installed .NET 8 host.");
			}

			mHostFxr = LoadLibraryExW(
				hostfxrPath.data(),
				nullptr,
				LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
			if (mHostFxr == nullptr) {
				throw runtime_error("Unable to load the installed .NET host.");
			}

			auto initialize = reinterpret_cast<hostfxr_initialize_for_runtime_config_fn>(
				LoadLibraryExport(mHostFxr, "hostfxr_initialize_for_runtime_config"));
			auto getDelegate = reinterpret_cast<hostfxr_get_runtime_delegate_fn>(
				LoadLibraryExport(mHostFxr, "hostfxr_get_runtime_delegate"));
			auto close = reinterpret_cast<hostfxr_close_fn>(
				LoadLibraryExport(mHostFxr, "hostfxr_close"));

			const std::filesystem::path executableDirectory = GetExecutableDirectory();
			const std::filesystem::path runtimeConfig =
				executableDirectory / L"MipAuth.Managed.runtimeconfig.json";
			hostfxr_handle context = nullptr;
			const int initializeResult = initialize(
				runtimeConfig.c_str(),
				nullptr,
				&context);
			if (initializeResult < 0 || context == nullptr) {
				throw runtime_error(
					"Unable to initialize .NET 8 for managed authentication.");
			}

			load_assembly_and_get_function_pointer_fn loadAssembly = nullptr;
			const int delegateResult = getDelegate(
				context,
				hdt_load_assembly_and_get_function_pointer,
				reinterpret_cast<void**>(&loadAssembly));
			close(context);
			if (delegateResult < 0 || loadAssembly == nullptr) {
				throw runtime_error(
					"Unable to obtain the .NET component loading delegate.");
			}

			const std::filesystem::path assembly =
				executableDirectory / L"MipAuth.Managed.dll";
			const int loadResult = loadAssembly(
				assembly.c_str(),
				L"MipAuth.Managed.NativeEntryPoint, MipAuth.Managed",
				L"AcquireToken",
				UNMANAGEDCALLERSONLY_METHOD,
				nullptr,
				reinterpret_cast<void**>(&mEntryPoint));
			if (loadResult < 0 || mEntryPoint == nullptr) {
				throw runtime_error(
					"Unable to load the managed authentication component.");
			}
		}

		int Invoke(NativeAuthRequest& request) const {
			return mEntryPoint(&request, static_cast<int32_t>(sizeof(request)));
		}

	private:
		HMODULE mHostFxr = nullptr;
		component_entry_point_fn mEntryPoint = nullptr;
	};

	const ManagedAuthHost& GetManagedAuthHost() {
		static const ManagedAuthHost host;
		return host;
	}

	const uint8_t* Bytes(const string& value) {
		return reinterpret_cast<const uint8_t*>(value.data());
	}

	int32_t CheckedLength(const string& value, const char* description) {
		if (value.size() > static_cast<size_t>(INT32_MAX)) {
			throw runtime_error(string(description) + " is too large.");
		}

		return static_cast<int32_t>(value.size());
	}

	string SanitizeError(const std::vector<uint8_t>& buffer) {
		string result;
		result.reserve(1024);
		for (const uint8_t byte : buffer) {
			if (byte == 0 || result.size() == 1024) {
				break;
			}

			result.push_back(byte < 0x20 || byte == 0x7f
				? ' '
				: static_cast<char>(byte));
		}

		return result.empty() ? "Managed authentication failed." : result;
	}
}

namespace sample {
	namespace auth {
		string AcquireToken(
			const string& username,
			const string& clientId,
			const string& resource,
			const string& authority,
			const string& claims) {
			std::vector<uint8_t> tokenBuffer(kResultBufferBytes);
			std::vector<uint8_t> errorBuffer(kResultBufferBytes);

			NativeAuthRequest request{};
			request.version = kAuthRequestVersion;
			request.sizeBytes = static_cast<uint32_t>(sizeof(request));
			request.username = Bytes(username);
			request.usernameLengthBytes = CheckedLength(username, "Username");
			request.clientId = Bytes(clientId);
			request.clientIdLengthBytes = CheckedLength(clientId, "Client ID");
			request.authority = Bytes(authority);
			request.authorityLengthBytes = CheckedLength(authority, "Authority");
			request.resource = Bytes(resource);
			request.resourceLengthBytes = CheckedLength(resource, "Resource");
			request.claims = Bytes(claims);
			request.claimsLengthBytes = CheckedLength(claims, "Claims");
			request.tokenBuffer = tokenBuffer.data();
			request.tokenBufferCapacityBytes = static_cast<int32_t>(tokenBuffer.size());
			request.errorBuffer = errorBuffer.data();
			request.errorBufferCapacityBytes = static_cast<int32_t>(errorBuffer.size());

			const int status = GetManagedAuthHost().Invoke(request);
			if (status != 0) {
				throw runtime_error(SanitizeError(errorBuffer));
			}

			const auto terminator = std::find(
				tokenBuffer.begin(),
				tokenBuffer.end(),
				static_cast<uint8_t>(0));
			if (terminator == tokenBuffer.end() || terminator == tokenBuffer.begin()) {
				throw runtime_error(
					"Managed authentication returned an invalid access token.");
			}

			for (auto it = tokenBuffer.begin(); it != terminator; ++it) {
				const auto value = static_cast<unsigned char>(*it);
				if (value < 0x21 || value > 0x7e) {
					throw runtime_error(
						"Managed authentication returned an invalid access token.");
				}
			}

			return string(
				reinterpret_cast<const char*>(tokenBuffer.data()),
				static_cast<size_t>(terminator - tokenBuffer.begin()));
		}
	}
}
