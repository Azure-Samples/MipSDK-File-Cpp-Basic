/*
 * Copyright (c) Microsoft Corporation. All rights reserved.
 * Licensed under the MIT License.
 */

using System.Runtime.InteropServices;
using System.Text;

namespace MipAuth.Managed.Tests;

public sealed class NativeEntryPointTests
{
    [Fact]
    public void InvalidAuthorityReturnsSanitizedErrorWithoutToken()
    {
        using NativeRequestFixture fixture = new(
            username: "user@example.com",
            clientId: "00000000-0000-0000-0000-000000000000",
            authority: "http://login.microsoftonline.com/organizations",
            resource: "https://api.aadrm.com",
            claims: "");

        int status = NativeEntryPoint.HandleRequest(
            fixture.RequestPointer,
            Marshal.SizeOf<NativeAuthRequest>());

        Assert.Equal((int)NativeAuthStatus.InvalidRequest, status);
        Assert.Equal(string.Empty, fixture.Token);
        Assert.Contains("HTTPS", fixture.Error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain('\r', fixture.Error);
        Assert.DoesNotContain('\n', fixture.Error);
    }

    [Fact]
    public void ShortResultBuffersAreRejectedBeforeAuthentication()
    {
        using NativeRequestFixture fixture = new(
            username: "user@example.com",
            clientId: "00000000-0000-0000-0000-000000000000",
            authority: "https://login.microsoftonline.com/organizations",
            resource: "https://api.aadrm.com",
            claims: "",
            resultBufferBytes: 1024);

        int status = NativeEntryPoint.HandleRequest(
            fixture.RequestPointer,
            Marshal.SizeOf<NativeAuthRequest>());

        Assert.Equal((int)NativeAuthStatus.InvalidRequest, status);
        Assert.Equal(string.Empty, fixture.Token);
        Assert.Contains("65536", fixture.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void NonObjectClaimsReturnInvalidRequest()
    {
        using NativeRequestFixture fixture = new(
            username: "user@example.com",
            clientId: "00000000-0000-0000-0000-000000000000",
            authority: "https://login.microsoftonline.com/organizations",
            resource: "https://api.aadrm.com",
            claims: "[]");

        int status = NativeEntryPoint.HandleRequest(
            fixture.RequestPointer,
            Marshal.SizeOf<NativeAuthRequest>());

        Assert.Equal((int)NativeAuthStatus.InvalidRequest, status);
        Assert.Equal(string.Empty, fixture.Token);
        Assert.Contains("Claims", fixture.Error, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class NativeRequestFixture : IDisposable
    {
        private readonly List<IntPtr> allocations = [];
        private readonly int resultBufferBytes;

        internal NativeRequestFixture(
            string username,
            string clientId,
            string authority,
            string resource,
            string claims,
            int resultBufferBytes = NativeAuthRequest.MinimumResultBufferBytes)
        {
            this.resultBufferBytes = resultBufferBytes;
            NativeAuthRequest request = new()
            {
                Version = NativeAuthRequest.CurrentVersion,
                SizeBytes = (uint)Marshal.SizeOf<NativeAuthRequest>(),
                Username = AllocateUtf8(username, out int usernameLength),
                UsernameLengthBytes = usernameLength,
                ClientId = AllocateUtf8(clientId, out int clientIdLength),
                ClientIdLengthBytes = clientIdLength,
                Authority = AllocateUtf8(authority, out int authorityLength),
                AuthorityLengthBytes = authorityLength,
                Resource = AllocateUtf8(resource, out int resourceLength),
                ResourceLengthBytes = resourceLength,
                Claims = AllocateUtf8(claims, out int claimsLength),
                ClaimsLengthBytes = claimsLength,
                TokenBuffer = Allocate(resultBufferBytes),
                TokenBufferCapacityBytes = resultBufferBytes,
                ErrorBuffer = Allocate(resultBufferBytes),
                ErrorBufferCapacityBytes = resultBufferBytes,
            };

            RequestPointer = Allocate(Marshal.SizeOf<NativeAuthRequest>());
            Marshal.StructureToPtr(request, RequestPointer, false);
        }

        internal IntPtr RequestPointer { get; }

        internal string Token =>
            Marshal.PtrToStringUTF8(
                Marshal.PtrToStructure<NativeAuthRequest>(RequestPointer).TokenBuffer) ?? "";

        internal string Error =>
            Marshal.PtrToStringUTF8(
                Marshal.PtrToStructure<NativeAuthRequest>(RequestPointer).ErrorBuffer) ?? "";

        public void Dispose()
        {
            foreach (IntPtr allocation in allocations)
            {
                Marshal.FreeHGlobal(allocation);
            }
        }

        private IntPtr AllocateUtf8(string value, out int length)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            length = bytes.Length;
            if (length == 0)
            {
                return IntPtr.Zero;
            }

            IntPtr pointer = Allocate(length);
            Marshal.Copy(bytes, 0, pointer, length);
            return pointer;
        }

        private IntPtr Allocate(int bytes)
        {
            IntPtr pointer = Marshal.AllocHGlobal(bytes);
            allocations.Add(pointer);
            byte[] zeros = new byte[bytes];
            Marshal.Copy(zeros, 0, pointer, bytes);
            return pointer;
        }
    }
}
