namespace DevicesApi.Api.Security;

/// <summary>Defensive response headers for a JSON API (OWASP Secure Headers recommendations).</summary>
internal static class SecurityHeaders
{
    private const string ApiCsp = "default-src 'none'; frame-ancestors 'none'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
                headers["Permissions-Policy"] = "accelerometer=(), camera=(), geolocation=(), microphone=(), payment=(), usb=()";

                // The interactive docs page loads scripts and styles; everything else is pure JSON.
                if (!context.Request.Path.StartsWithSegments("/scalar"))
                {
                    headers.ContentSecurityPolicy = ApiCsp;
                }

                // Representations are revalidated with ETags; nothing is stored by shared caches.
                if (context.Request.Path.StartsWithSegments("/api") && !headers.ContainsKey("Cache-Control"))
                {
                    headers.CacheControl = "no-cache, private";
                }

                return Task.CompletedTask;
            });

            return next(context);
        });
}
