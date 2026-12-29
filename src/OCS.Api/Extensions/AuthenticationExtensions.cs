using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using OCS.Api.Authorization;
using OCS.Api.Configuration;
using OCS.Api.Consts;
using OCS.Api.Interfaces.Repositories;

namespace OCS.Api.Extensions;

public static class AuthenticationExtensions
{
    internal const string CorsPolicyName = "OcsClients";

    public static IServiceCollection AddJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var issuer = JwtDefaults.ResolveIssuer(configuration);
        var audience = JwtDefaults.ResolveAudience(configuration);
        var key = JwtDefaults.ResolveKey(configuration);

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = issuer,
                    ValidateAudience = true,
                    ValidAudience = audience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                    ClockSkew = TimeSpan.Zero
                };

                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (context.Request.Cookies.TryGetValue("ocs_session", out var cookieToken) && !string.IsNullOrWhiteSpace(cookieToken))
                        {
                            context.Token = cookieToken;
                        }

                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        var sidClaim = context.Principal?.FindFirst("sid")?.Value
                                       ?? context.Principal?.FindFirst(JwtRegisteredClaimNames.Sid)?.Value;

                        if (string.IsNullOrWhiteSpace(sidClaim) || !Guid.TryParse(sidClaim, out var sessionId))
                        {
                            context.Fail("Missing or invalid session identifier.");
                            return;
                        }

                        var unitOfWork = context.HttpContext.RequestServices.GetRequiredService<IUnitOfWork>();
                        var timeProvider = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();

                        var session = await unitOfWork.AuthRepository.GetSessionByIdAsync(sessionId, context.HttpContext.RequestAborted);
                        if (session is null)
                        {
                            context.Fail("Session not found.");
                            return;
                        }

                        if (session.RevokedAt.HasValue)
                        {
                            context.Fail("Session has been revoked.");
                            return;
                        }

                        var now = timeProvider.GetUtcNow();
                        if (now >= session.ExpiresAt)
                        {
                            context.Fail("Session has expired.");
                            return;
                        }

                        var subject = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                        if (session.Account is null || session.Account.Status != AccountStatus.Active
                            || session.Account.EmailVerifiedAt is null || !Guid.TryParse(subject, out var accountId)
                            || accountId != session.AccountId)
                        {
                            context.Fail("Account is inactive or locked.");
                            return;
                        }

                        // Authorization must use current roles, not claims from a stale JWT.
                        if (context.Principal?.Identity is ClaimsIdentity identity)
                        {
                            foreach (var role in identity.FindAll(ClaimTypes.Role).ToList())
                            {
                                identity.RemoveClaim(role);
                            }

                            foreach (var role in session.Account.AccountRoles.Select(x => x.Role?.Code).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())
                            {
                                identity.AddClaim(new Claim(ClaimTypes.Role, role!));
                            }
                        }
                    },
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.ContentType = "application/problem+json";
                        context.Response.Headers.CacheControl = "no-store";

                        var problem = new ProblemDetails
                        {
                            Status = StatusCodes.Status401Unauthorized,
                            Title = "Phiên đăng nhập không hợp lệ hoặc đã hết hạn."
                        };
                        problem.Extensions["code"] = "UNAUTHORIZED";
                        problem.Extensions["traceId"] = context.HttpContext.TraceIdentifier;

                        await context.Response.WriteAsync(JsonSerializer.Serialize(problem));
                    },
                    OnForbidden = async context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        context.Response.ContentType = "application/problem+json";
                        context.Response.Headers.CacheControl = "no-store";

                        var problem = new ProblemDetails
                        {
                            Status = StatusCodes.Status403Forbidden,
                            Title = "Bạn không có quyền thực hiện thao tác này."
                        };
                        problem.Extensions["code"] = "FORBIDDEN";
                        problem.Extensions["traceId"] = context.HttpContext.TraceIdentifier;

                        await context.Response.WriteAsync(JsonSerializer.Serialize(problem));
                    }
                };
            });

        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddAuthorization(options =>
        {
            options.AddPolicy(AuthorizationPolicies.ShopAccess, policy =>
                policy.RequireAuthenticatedUser().AddRequirements(new ShopAccessRequirement()));
            foreach (var permission in PermissionCatalog.All)
            {
                options.AddPolicy(permission.Code, policy =>
                    policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permission.Code)));
            }
        });

        return services;
    }

    public static IServiceCollection AddCorsPolicy(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var allowedOrigins = configuration
            .GetSection("Cors:AllowedOrigins")
            .Get<string[]>() ?? ["http://localhost:3000", "http://localhost:5173"];

        var allowedOriginSet = new HashSet<string>(
            allowedOrigins.Where(origin => !string.IsNullOrWhiteSpace(origin)),
            StringComparer.OrdinalIgnoreCase);

        services.AddCors(options => options.AddPolicy(CorsPolicyName, policy =>
        {
            policy.SetIsOriginAllowed(origin =>
            {
                if (allowedOriginSet.Contains(origin))
                {
                    return true;
                }

                if (Uri.TryCreate(origin, UriKind.Absolute, out var uri))
                {
                    return uri.Host is "localhost" or "127.0.0.1";
                }

                return false;
            })
                .AllowAnyHeader()
                .AllowAnyMethod()
                .WithExposedHeaders("X-Otp-Expiry-Minutes", "X-Otp-Resend-Seconds")
                .AllowCredentials();
        }));

        return services;
    }
}
