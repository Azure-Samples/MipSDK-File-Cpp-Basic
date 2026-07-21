/*
 * Copyright (c) Microsoft Corporation. All rights reserved.
 * Licensed under the MIT License.
 */

namespace MipAuth.Managed.Tests;

public sealed class ChallengeValidatorTests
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
    public void NormalizeAuthorityAcceptsSupportedAuthorities(
        string value,
        string username,
        string expected) =>
        Assert.Equal(expected, ChallengeValidator.NormalizeAuthority(value, username));

    [Theory]
    [InlineData("http://login.microsoftonline.com/organizations")]
    [InlineData("https://login.microsoftonline.com:444/organizations")]
    [InlineData("https://login.microsoftonline.com/organizations/extra")]
    [InlineData("https://login.microsoftonline.com/tenant/../organizations")]
    [InlineData("https://login.microsoftonline.com/%2f")]
    [InlineData("https://login.microsoftonline.com.evil.example/organizations")]
    [InlineData("https://user@login.microsoftonline.com/organizations")]
    [InlineData("https://login.microsoftonline.com/organizations?x=1")]
    [InlineData("https://login.microsoftonline.us/organizations")]
    public void NormalizeAuthorityRejectsMalformedOrUnsupportedAuthorities(string value) =>
        Assert.Throws<ArgumentException>(() =>
            ChallengeValidator.NormalizeAuthority(value, "user@contoso.com"));

    [Theory]
    [InlineData("user")]
    [InlineData("user@bad..example")]
    [InlineData("user@-bad.example")]
    public void NormalizeAuthorityRejectsInvalidDerivedTenant(string username) =>
        Assert.Throws<ArgumentException>(() =>
            ChallengeValidator.NormalizeAuthority(
                "https://login.microsoftonline.com/common",
                username));

    [Theory]
    [InlineData("https://aadrm.com", "https://aadrm.com/.default")]
    [InlineData("https://api.aadrm.com", "https://api.aadrm.com/.default")]
    [InlineData(
        "https://dataservice.protection.outlook.com",
        "https://dataservice.protection.outlook.com/.default")]
    [InlineData("https://substrate.office.com", "https://substrate.office.com/.default")]
    [InlineData(
        "https://syncservice.o365syncservice.com/",
        "https://syncservice.o365syncservice.com/.default")]
    [InlineData(
        "https://syncservice.o365syncservice.com",
        "https://syncservice.o365syncservice.com/.default")]
    public void NormalizeScopeAcceptsSupportedResources(string value, string expected) =>
        Assert.Equal(expected, ChallengeValidator.NormalizeScope(value));

    [Theory]
    [InlineData("http://api.aadrm.com")]
    [InlineData("https://tenant.rms.eu.aadrm.com")]
    [InlineData("https://api.aadrm.cn")]
    [InlineData("https://api.aadrm.us")]
    [InlineData("https://protection.outlook.com")]
    [InlineData("https://api.aadrm.com/path")]
    [InlineData("https://bad..aadrm.com")]
    [InlineData("https://api.aadrm.com.evil.example")]
    [InlineData("https://api.aadrm.com#fragment")]
    public void NormalizeScopeRejectsMalformedOrUnsupportedResources(string value) =>
        Assert.Throws<ArgumentException>(() => ChallengeValidator.NormalizeScope(value));

    [Fact]
    public void NormalizeClaimsAcceptsJsonObject()
    {
        const string claims = """{"access_token":{"xms_cc":{"values":["cp1"]}}}""";
        Assert.Equal(claims, ChallengeValidator.NormalizeClaims(claims));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"claims\"")]
    [InlineData("{")]
    public void NormalizeClaimsRejectsNonObjectJson(string claims) =>
        Assert.Throws<ArgumentException>(() => ChallengeValidator.NormalizeClaims(claims));
}
