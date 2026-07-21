/*
 * Copyright (c) Microsoft Corporation. All rights reserved.
 * Licensed under the MIT License.
 */

namespace MipAuth.Managed.Tests;

public sealed class TokenAcquirerTests
{
    [Theory]
    [InlineData(
        "https://login.microsoftonline.com/common",
        "user@contoso.onmicrosoft.com",
        "https://login.microsoftonline.com/contoso.onmicrosoft.com")]
    [InlineData(
        "https://login.microsoftonline.com/organizations",
        "user@contoso.com",
        "https://login.microsoftonline.com/contoso.com")]
    public void NormalizeAuthorityForMsal_ConvertsTenantIndependentAuthorities(
        string authority,
        string username,
        string expected)
    {
        Assert.Equal(expected, TokenAcquirer.NormalizeAuthorityForMsal(authority, username));
    }

    [Fact]
    public void NormalizeAuthorityForMsal_LeavesTenantSpecificAuthorityUnchanged()
    {
        const string authority = "https://login.microsoftonline.com/contoso.onmicrosoft.com/";
        Assert.Equal(
            "https://login.microsoftonline.com/contoso.onmicrosoft.com",
            TokenAcquirer.NormalizeAuthorityForMsal(authority, "user@contoso.onmicrosoft.com"));
    }

    [Fact]
    public void NormalizeAuthorityForMsal_InvalidUsernameForCommonThrows()
    {
        Assert.Throws<ArgumentException>(() =>
            TokenAcquirer.NormalizeAuthorityForMsal(
                "https://login.microsoftonline.com/common",
                "user"));
    }
}
