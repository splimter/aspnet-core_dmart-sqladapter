namespace DmartMDWDemo.Extensions;

public static class HttpContextExtensions
{
    // dmart issues tokens with NameClaimType=sub, so both User.Identity?.Name
    // and the raw "sub" claim resolve to the shortname. Either works; we look
    // at the claim first because Identity.Name can be null when the claim
    // type isn't wired up for whatever reason.
    public static string? GetActor(this HttpContext ctx) =>
        ctx.User.FindFirst("sub")?.Value ?? ctx.User.Identity?.Name;
}
