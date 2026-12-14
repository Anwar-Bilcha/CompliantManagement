using Gcmp.SharedKernel;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Gcmp.Api.Infrastructure;

/// <summary>Maps exceptions to RFC 7807 problem details. Unexpected errors never leak internal details.</summary>
public sealed class ProblemExceptionHandler(ILogger<ProblemExceptionHandler> logger, IHostEnvironment env) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        int status;
        string code, title;
        object? errors = null;
        switch (exception)
        {
            case ValidationFailedException v:
                (status, code, title) = (400, v.Code, v.Message);
                errors = v.Errors.Select(e => new { field = e.Field, code = e.Code, message = e.Message, @params = e.Params });
                break;
            case AppException a:
                (status, code, title) = (a.StatusCode, a.Code, a.Message);
                break;
            case DbUpdateConcurrencyException:
                (status, code, title) = (409, "concurrency.conflict", "The record was changed by someone else. Reload and try again.");
                break;
            case BadHttpRequestException b:
                (status, code, title) = (b.StatusCode, "request.invalid", "The request could not be read.");
                break;
            case OperationCanceledException when ct.IsCancellationRequested:
                return true;
            default:
                logger.LogError(exception, "Unhandled error for {Method} {Path}", http.Request.Method, http.Request.Path);
                (status, code, title) = (500, "server.error", "An unexpected error occurred. Please try again; if the problem persists, contact support with the trace id.");
                break;
        }
        http.Response.StatusCode = status;
        await http.Response.WriteAsJsonAsync(new
        {
            type = "about:blank", title, status, code, traceId = http.TraceIdentifier, errors,
            detail = env.IsDevelopment() && status == 500 ? exception.Message : null
        }, options: null, contentType: "application/problem+json", cancellationToken: ct);
        return true;
    }
}

public static class SecurityHeaders
{
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use(async (http, next) =>
    {
        var h = http.Response.Headers;
        h.XContentTypeOptions = "nosniff";
        h.XFrameOptions = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        h.ContentSecurityPolicy = http.Request.Path.StartsWithSegments("/api")
            ? "default-src 'none'; img-src 'self' data:; style-src 'unsafe-inline'; frame-ancestors 'none'"
            : "default-src 'self'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; font-src 'self' data:; connect-src 'self'; frame-src 'self' blob: data:; worker-src 'self'; manifest-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
        await next();
    });
}
