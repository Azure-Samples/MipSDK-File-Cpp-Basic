/*
 * Copyright (c) Microsoft Corporation. All rights reserved.
 * Licensed under the MIT License.
 */

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Identity.Client;

namespace MipAuth.Managed;

public static class NativeEntryPoint
{
    private const int MaximumInputBytes = 64 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    [UnmanagedCallersOnly(
        EntryPoint = "MipAuth_AcquireToken",
        CallConvs = [typeof(CallConvCdecl)])]
    public static int AcquireToken(IntPtr args, int sizeBytes) =>
        HandleRequest(args, sizeBytes);

    internal static int HandleRequest(IntPtr args, int sizeBytes)
    {
        NativeAuthRequest request = default;
        bool canWriteError = false;

        try
        {
            int expectedSize = Marshal.SizeOf<NativeAuthRequest>();
            if (args == IntPtr.Zero || sizeBytes != expectedSize)
            {
                return (int)NativeAuthStatus.InvalidRequest;
            }

            request = Marshal.PtrToStructure<NativeAuthRequest>(args);
            canWriteError = IsWritableBuffer(
                request.ErrorBuffer,
                request.ErrorBufferCapacityBytes);

            ValidateRequest(request, expectedSize);
            ClearBuffer(request.TokenBuffer, request.TokenBufferCapacityBytes);
            ClearBuffer(request.ErrorBuffer, request.ErrorBufferCapacityBytes);

            string username = ReadInput(
                request.Username,
                request.UsernameLengthBytes,
                "Username",
                allowEmpty: false);
            string clientId = ReadInput(
                request.ClientId,
                request.ClientIdLengthBytes,
                "Client ID",
                allowEmpty: false);
            string authority = ReadInput(
                request.Authority,
                request.AuthorityLengthBytes,
                "Authority",
                allowEmpty: false);
            string scope = NormalizeScopeFromResource(ReadInput(
                request.Resource,
                request.ResourceLengthBytes,
                "Resource",
                allowEmpty: false));
            string claims = ReadInput(
                request.Claims,
                request.ClaimsLengthBytes,
                "Claims",
                allowEmpty: true);

            string token = TokenAcquirer.AcquireAsync(
                    username,
                    clientId,
                    authority,
                    scope,
                    claims)
                .GetAwaiter()
                .GetResult();
            if (string.IsNullOrEmpty(token)
                || token.Length > 65535
                || token.Any(character => character is < '\x21' or > '\x7e'))
            {
                throw new MsalException(
                    "invalid_access_token",
                    "Authentication returned an invalid access token.");
            }

            if (!TryWriteUtf8(request.TokenBuffer, request.TokenBufferCapacityBytes, token))
            {
                WriteError(request, "The token result buffer is too small.");
                return (int)NativeAuthStatus.BufferTooSmall;
            }

            return (int)NativeAuthStatus.Success;
        }
        catch (ArgumentException exception)
        {
            if (canWriteError)
            {
                WriteError(request, exception.Message);
            }

            return (int)NativeAuthStatus.InvalidRequest;
        }
        catch (OperationCanceledException)
        {
            if (canWriteError)
            {
                WriteError(request, "Authentication was canceled.");
            }

            return (int)NativeAuthStatus.AuthenticationFailed;
        }
        catch (MsalException exception)
        {
            if (canWriteError)
            {
                string errorCode = Sanitize(exception.ErrorCode, 128);
                WriteError(
                    request,
                    string.IsNullOrEmpty(errorCode)
                        ? "Authentication failed."
                        : $"Authentication failed ({errorCode}).");
            }

            return (int)NativeAuthStatus.AuthenticationFailed;
        }
        catch
        {
            if (canWriteError)
            {
                WriteError(request, "Authentication failed.");
            }

            return (int)NativeAuthStatus.InternalError;
        }
    }

    private static void ValidateRequest(NativeAuthRequest request, int expectedSize)
    {
        if (request.Version != NativeAuthRequest.CurrentVersion
            || request.SizeBytes != expectedSize)
        {
            throw new ArgumentException("The managed authentication request version is not supported.");
        }

        ValidateInput(request.Username, request.UsernameLengthBytes, "Username", false);
        ValidateInput(request.ClientId, request.ClientIdLengthBytes, "Client ID", false);
        ValidateInput(request.Authority, request.AuthorityLengthBytes, "Authority", false);
        ValidateInput(request.Resource, request.ResourceLengthBytes, "Resource", false);
        ValidateInput(request.Claims, request.ClaimsLengthBytes, "Claims", true);

        if (!IsWritableBuffer(request.TokenBuffer, request.TokenBufferCapacityBytes)
            || !IsWritableBuffer(request.ErrorBuffer, request.ErrorBufferCapacityBytes)
            || request.TokenBufferCapacityBytes < NativeAuthRequest.MinimumResultBufferBytes
            || request.ErrorBufferCapacityBytes < NativeAuthRequest.MinimumResultBufferBytes)
        {
            throw new ArgumentException(
                "Token and error buffers must each be at least 65536 bytes.");
        }
    }

    private static void ValidateInput(
        IntPtr pointer,
        int lengthBytes,
        string description,
        bool allowEmpty)
    {
        if (lengthBytes < 0
            || lengthBytes > MaximumInputBytes
            || (!allowEmpty && lengthBytes == 0)
            || (lengthBytes > 0 && pointer == IntPtr.Zero))
        {
            throw new ArgumentException($"{description} is invalid.");
        }
    }

    private static string ReadInput(
        IntPtr pointer,
        int lengthBytes,
        string description,
        bool allowEmpty)
    {
        if (lengthBytes == 0)
        {
            return allowEmpty ? string.Empty : throw new ArgumentException($"{description} is required.");
        }

        byte[] bytes = new byte[lengthBytes];
        Marshal.Copy(pointer, bytes, 0, bytes.Length);
        string value;
        try
        {
            value = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new ArgumentException($"{description} is not valid UTF-8.");
        }

        if (value.Contains('\0'))
        {
            throw new ArgumentException($"{description} contains an invalid character.");
        }

        return value;
    }

    private static bool IsWritableBuffer(IntPtr pointer, int capacityBytes) =>
        pointer != IntPtr.Zero && capacityBytes > 0;

    private static void ClearBuffer(IntPtr pointer, int capacityBytes)
    {
        if (IsWritableBuffer(pointer, capacityBytes))
        {
            Marshal.WriteByte(pointer, 0);
        }
    }

    private static bool TryWriteUtf8(IntPtr buffer, int capacityBytes, string value)
    {
        byte[] bytes = StrictUtf8.GetBytes(value);
        if (bytes.Length >= capacityBytes)
        {
            ClearBuffer(buffer, capacityBytes);
            return false;
        }

        Marshal.Copy(bytes, 0, buffer, bytes.Length);
        Marshal.WriteByte(buffer, bytes.Length, 0);
        return true;
    }

    private static string NormalizeScopeFromResource(string resource)
    {
        if (string.IsNullOrWhiteSpace(resource))
        {
            throw new ArgumentException("Resource is required.");
        }

        string trimmed = resource.TrimEnd('/');
        if (trimmed.EndsWith("/.default", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return $"{trimmed}/.default";
    }

    private static void WriteError(NativeAuthRequest request, string message)
    {
        ClearBuffer(request.TokenBuffer, request.TokenBufferCapacityBytes);
        TryWriteUtf8(
            request.ErrorBuffer,
            request.ErrorBufferCapacityBytes,
            Sanitize(message, 1024));
    }

    private static string Sanitize(string? value, int maximumLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        string sanitized = new(
            value.Select(character => char.IsControl(character) ? ' ' : character).ToArray());
        return sanitized.Length <= maximumLength
            ? sanitized
            : sanitized[..maximumLength];
    }
}
