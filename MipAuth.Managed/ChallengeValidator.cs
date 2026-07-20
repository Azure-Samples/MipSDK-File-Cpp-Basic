/*
 * Copyright (c) Microsoft Corporation. All rights reserved.
 * Licensed under the MIT License.
 */

using System.Text.Json;
using System.Text.RegularExpressions;

namespace MipAuth.Managed;

internal static partial class ChallengeValidator
{
    private static readonly HashSet<string> SupportedAuthorityHosts =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "login.chinacloudapi.cn",
            "login.microsoftonline.com",
            "login.microsoftonline.de",
            "login.microsoftonline.us",
            "login.partner.microsoftonline.cn",
            "login.usgovcloudapi.net",
            "login.windows.net",
        };

    private static readonly HashSet<string> SupportedResourceHosts =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "api.aadrm.cn",
            "api.aadrm.com",
            "api.aadrm.us",
            "dataservice.protection.outlook.com",
            "protection.outlook.com",
            "syncservice.o365syncservice.com",
        };

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9.-]{0,253}[A-Za-z0-9])?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex TenantPattern();

    internal static string NormalizeAuthority(string authority, string username)
    {
        Uri uri = ParseHttpsUri(authority, "Authority");
        if (!SupportedAuthorityHosts.Contains(uri.IdnHost))
        {
            throw new ArgumentException("Authority host is not supported.");
        }

        string path = GetRawPath(authority);
        if (path.EndsWith("/", StringComparison.Ordinal))
        {
            path = path[..^1];
        }

        if (!path.StartsWith("/", StringComparison.Ordinal)
            || path.Length < 2
            || path[1..].Contains('/', StringComparison.Ordinal)
            || Uri.UnescapeDataString(path) != path)
        {
            throw new ArgumentException(
                "Authority must contain exactly one unescaped tenant path segment.");
        }

        string tenant = path[1..];
        if (!TenantPattern().IsMatch(tenant))
        {
            throw new ArgumentException("Authority tenant path is invalid.");
        }

        if (tenant.Equals("common", StringComparison.OrdinalIgnoreCase)
            || tenant.Equals("organizations", StringComparison.OrdinalIgnoreCase))
        {
            tenant = GetTenantDomain(username);
        }

        return $"https://{uri.IdnHost.ToLowerInvariant()}/{tenant}";
    }

    internal static string NormalizeScope(string resource)
    {
        Uri uri = ParseHttpsUri(resource, "Resource");
        string host = uri.IdnHost.ToLowerInvariant();
        bool isAadrmSubdomain =
            host.EndsWith(".aadrm.com", StringComparison.OrdinalIgnoreCase)
            && !host.Equals("aadrm.com", StringComparison.OrdinalIgnoreCase);

        if (!SupportedResourceHosts.Contains(host) && !isAadrmSubdomain)
        {
            throw new ArgumentException("Resource host is not supported.");
        }

        if (GetRawPath(resource) is not ("" or "/"))
        {
            throw new ArgumentException("Resource must not contain a path.");
        }

        return $"https://{host}/.default";
    }

    internal static string NormalizeClaims(string claims)
    {
        if (string.IsNullOrEmpty(claims))
        {
            return string.Empty;
        }

        if (claims.Length > 64 * 1024)
        {
            throw new ArgumentException("Claims are invalid.");
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(claims);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("Claims are invalid.");
            }
        }
        catch (JsonException)
        {
            throw new ArgumentException("Claims are invalid.");
        }

        return claims;
    }

    private static Uri ParseHttpsUri(string value, string description)
    {
        if (string.IsNullOrEmpty(value)
            || value.Any(character => character <= 0x20 || character == '\\')
            || value.Contains('%'))
        {
            throw new ArgumentException($"{description} contains an invalid character.");
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            || !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(uri.Host))
        {
            throw new ArgumentException($"{description} must be a valid HTTPS URL.");
        }

        if (uri.HostNameType != UriHostNameType.Dns
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.Port != 443)
        {
            throw new ArgumentException(
                $"{description} must use a DNS host and the default HTTPS port without user information.");
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException($"{description} must not contain a query or fragment.");
        }

        string escapedHost = uri.GetComponents(UriComponents.Host, UriFormat.UriEscaped);
        if (!escapedHost.Equals(uri.IdnHost, StringComparison.OrdinalIgnoreCase)
            || !IsValidDnsHost(uri.IdnHost))
        {
            throw new ArgumentException($"{description} contains an invalid host.");
        }

        return uri;
    }

    private static string GetRawPath(string value)
    {
        int schemeSeparator = value.IndexOf("://", StringComparison.Ordinal);
        int pathStart = value.IndexOf('/', schemeSeparator + 3);
        return pathStart < 0 ? string.Empty : value[pathStart..];
    }

    private static bool IsValidDnsHost(string host)
    {
        if (host.Length is 0 or > 253 || host.Any(character => character > 0x7f))
        {
            return false;
        }

        foreach (string label in host.Split('.'))
        {
            if (label.Length is 0 or > 63
                || !char.IsAsciiLetterOrDigit(label[0])
                || !char.IsAsciiLetterOrDigit(label[^1])
                || label.Any(character =>
                    !char.IsAsciiLetterOrDigit(character) && character != '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static string GetTenantDomain(string username)
    {
        int separator = username.LastIndexOf('@');
        string domain = separator > 0 && separator < username.Length - 1
            ? username[(separator + 1)..].ToLowerInvariant()
            : string.Empty;
        if (!IsValidDnsHost(domain))
        {
            throw new ArgumentException("Username must contain a valid tenant domain.");
        }

        return domain;
    }
}
