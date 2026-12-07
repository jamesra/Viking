// Copyright (c) Brock Allen & Dominick Baier. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.

using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Duende.IdentityServer;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Test;

namespace DevTest
{
    public static class Config
    {
        /// <summary>
        /// The one volume (annotation server) the test stack serves: the AnnotationTest database behind
        /// https://localhost:5019 (Servers/IdentityServer/DevTest/AnnotationTest.VikingXML). Viking scopes its
        /// volume token by this name ({name}.Read, .Annotate, .Review), so it must match the VikingXML Volume Name.
        /// </summary>
        public const string TestVolumeName = "AnnotationTest";

        /// <summary>Every annotation right, granted to every test user on <see cref="TestVolumeName"/>. VikingAU needs Review.</summary>
        public static readonly string[] TestVolumePermissions = { "Read", "Annotate", "Review" };

        /// <summary>
        /// Secret of the Viking desktop client: Viking.Tokens IdentityClientSecret.DesktopFallback, which Viking and
        /// VikingAU send when neither ApiClientSecret nor IDENTITY_SERVER_SECRET is set, so they sign in here unchanged.
        /// </summary>
        public const string VikingClientSecret = "Correct Horse Battery Staple";

        static IEnumerable<string> TestVolumeScopes()
        {
            foreach (string permission in TestVolumePermissions)
                yield return $"{TestVolumeName}.{permission}";
        }

        // scopes define the resources in your system
        public static IEnumerable<IdentityResource> GetIdentityResources()
        {
            return new List<IdentityResource>
            {
                new IdentityResources.OpenId(),
                new IdentityResources.Profile(),
            };
        }

        // The user the gRPC tests sign in as (Clients/WebAnnotationModel.gRPC.Tests/appsettings.json, TestIdentity).
        public static List<TestUser> GetTestUsers()
        {
            return new List<TestUser>
            {
                new TestUser { SubjectId = "1", Username = "testuser", Password = "Testing123!" }
            };
        }

        public static IEnumerable<ApiResource> GetApiResources()
        {
            return new List<ApiResource>
            {
                new ApiResource("api1", "My API"),

                // The gRPC annotation service (Servers/GrpcAnnotationService) requires this scope and also
                // accepts the Viking.Annotation.API audience. Its introspection client below authenticates
                // with the secret that docker-env-template.txt ships.
                new ApiResource("Viking.Annotation.API", "Viking annotation service")
                {
                    Scopes = { "Viking.Annotation" }
                }
            };
        }

        public static IEnumerable<ApiScope> GetApiScopes()
        {
            var scopes = new List<ApiScope>
            {
                new ApiScope("api1", "My API"),
                new ApiScope("Viking.Annotation", "Viking annotation service")
            };

            // The real Identity serves one scope per annotation server and right; Viking asks for them by name.
            foreach (string scope in TestVolumeScopes())
                scopes.Add(new ApiScope(scope));

            return scopes;
        }

        // clients want to access resources (aka scopes)
        public static IEnumerable<Client> GetClients()
        {
            // client credentials client
            return new List<Client>
            {
                new Client
                {
                    ClientId = "client",
                    AllowedGrantTypes = GrantTypes.ClientCredentials,

                    ClientSecrets =
                    {
                        new Secret("secret".Sha256())
                    },
                    AllowedScopes = { "api1" }
                },

                // The Viking desktop client and VikingAU (Viking.Tokens VolumeAuthHelper, LoginViewModel): password grant
                // for the user, first with "openid profile Viking.Annotation" (the token for the Permissions API below),
                // then with "openid Viking.Annotation AnnotationTest.Read ...". JWT access tokens, as the real Identity
                // issues for this client (IdentityServerStandalone/IdentityServerVikingClientStore.cs); the real one
                // also allows the authorization code flow, which neither program uses.
                new Client
                {
                    ClientId = "Viking",
                    AllowedGrantTypes = { GrantType.ResourceOwnerPassword, GrantType.ClientCredentials },

                    ClientSecrets =
                    {
                        new Secret(VikingClientSecret.Sha256())
                    },
                    AllowedScopes = new[]
                    {
                        IdentityServerConstants.StandardScopes.OpenId,
                        IdentityServerConstants.StandardScopes.Profile,
                        "Viking.Annotation"
                    }.Concat(TestVolumeScopes()).ToList()
                },

                // resource owner password grant client
                new Client
                {
                    ClientId = "ro.viking",
                    AllowedGrantTypes = GrantTypes.ResourceOwnerPassword,

                    // The tests' IdentityClient:ClientSecret (appsettings.json).
                    ClientSecrets =
                    {
                        new Secret("CorrectHorseBatteryStaple".Sha256())
                    },
                    // The volume rights scopes too: the gRPC annotation service requires AnnotationTest.Read/.Annotate.
                    AllowedScopes = new[] { "openid", "api1", "Viking.Annotation" }.Concat(TestVolumeScopes()).ToList()
                },

                // Introspection client of the gRPC annotation service (IdentityServer__ClientId/ClientSecret
                // in the container env file). Holding the scope lets it introspect reference tokens that carry it.
                new Client
                {
                    ClientId = "grpc-annotation",
                    AllowedGrantTypes = GrantTypes.ClientCredentials,

                    ClientSecrets =
                    {
                        new Secret("DevTestIntrospectionSecret".Sha256())
                    },
                    AllowedScopes = { "Viking.Annotation" }
                },

                // OpenID Connect hybrid flow and client credentials client (MVC)
                new Client
                {
                    ClientId = "mvc",
                    ClientName = "MVC Client",
                    AllowedGrantTypes = GrantTypes.HybridAndClientCredentials,

                    RequireConsent = true,

                    ClientSecrets =
                    {
                        new Secret("secret".Sha256())
                    },

                    RedirectUris = { "https://localhost:5002/signin-oidc" },
                    PostLogoutRedirectUris = { "https://localhost:5002/signout-callback-oidc" },

                    AllowedScopes =
                    {
                        IdentityServerConstants.StandardScopes.OpenId,
                        IdentityServerConstants.StandardScopes.Profile,
                        "api1"
                    },
                    AllowOfflineAccess = true
                }
            };
        }
    }
}