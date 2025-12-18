namespace PaymentsService.Infrastructure;

public static class UserId
{
    public const string HeaderName = "X-User-Id";

    public static string? From(HttpContext ctx)
    {
        if (!ctx.Request.Headers.TryGetValue(HeaderName, out var values)) return null;
        var v = values.ToString();
        return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
    }
}


