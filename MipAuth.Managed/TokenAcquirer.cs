/*
 * Copyright (c) Microsoft Corporation. All rights reserved.
 * Licensed under the MIT License.
 */

using System.Collections.Concurrent;
using Microsoft.Identity.Client;

namespace MipAuth.Managed;

internal static class TokenAcquirer
{
    private static readonly ConcurrentDictionary<string, IPublicClientApplication> Applications =
        new(StringComparer.Ordinal);

    internal static async Task<string> AcquireAsync(
        string username,
        string clientId,
        string authority,
        string scope,
        string claims)
    {
        string cacheKey = $"{clientId}\n{authority}";
        IPublicClientApplication application = Applications.GetOrAdd(
            cacheKey,
            _ => PublicClientApplicationBuilder
                .Create(clientId)
                .WithAuthority(authority)
                .WithDefaultRedirectUri()
                .Build());

        IEnumerable<IAccount> accounts = await application.GetAccountsAsync().ConfigureAwait(false);
        foreach (IAccount account in accounts.Where(
                     account => string.Equals(
                         account.Username,
                         username,
                         StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                AcquireTokenSilentParameterBuilder silent =
                    application.AcquireTokenSilent([scope], account);
                if (!string.IsNullOrEmpty(claims))
                {
                    silent = silent.WithClaims(claims);
                }

                AuthenticationResult result = await silent.ExecuteAsync().ConfigureAwait(false);
                return result.AccessToken;
            }
            catch (MsalUiRequiredException)
            {
            }
        }

        AcquireTokenInteractiveParameterBuilder interactive =
            application.AcquireTokenInteractive([scope])
                .WithLoginHint(username)
                .WithUseEmbeddedWebView(false);
        if (!string.IsNullOrEmpty(claims))
        {
            interactive = interactive.WithClaims(claims);
        }

        AuthenticationResult interactiveResult =
            await interactive.ExecuteAsync().ConfigureAwait(false);
        return interactiveResult.AccessToken;
    }
}
