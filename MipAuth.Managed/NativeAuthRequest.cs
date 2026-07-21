/*
 * Copyright (c) Microsoft Corporation. All rights reserved.
 * Licensed under the MIT License.
 */

using System.Runtime.InteropServices;

namespace MipAuth.Managed;

internal enum NativeAuthStatus
{
    Success = 0,
    InvalidRequest = 1,
    AuthenticationFailed = 2,
    BufferTooSmall = 3,
    InternalError = 4,
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeAuthRequest
{
    internal const uint CurrentVersion = 1;
    internal const int MinimumResultBufferBytes = 64 * 1024;

    internal uint Version;
    internal uint SizeBytes;

    internal IntPtr Username;
    internal int UsernameLengthBytes;
    internal int UsernameReserved;

    internal IntPtr ClientId;
    internal int ClientIdLengthBytes;
    internal int ClientIdReserved;

    internal IntPtr Authority;
    internal int AuthorityLengthBytes;
    internal int AuthorityReserved;

    internal IntPtr Resource;
    internal int ResourceLengthBytes;
    internal int ResourceReserved;

    internal IntPtr Claims;
    internal int ClaimsLengthBytes;
    internal int ClaimsReserved;

    internal IntPtr TokenBuffer;
    internal int TokenBufferCapacityBytes;
    internal int TokenBufferReserved;

    internal IntPtr ErrorBuffer;
    internal int ErrorBufferCapacityBytes;
    internal int ErrorBufferReserved;
}
