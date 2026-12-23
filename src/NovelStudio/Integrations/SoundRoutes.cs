using Base.Core;
using Base.Service;

namespace NovelStudio.Studio;

/// <summary>
/// The sounds and audio plays for the player, only for their owner: the session of the person, then the service that reads the file (SEC-03, DATA-03). A range request is answered, so a
/// player can jump.
/// </summary>
public static class SoundRoutes
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/studio/pieces/{id:guid}/sound", (HttpContext ctx, Guid id, ReadPieceSound service) => SendAsync(ctx, service, id));
        app.MapGet("/studio/figures/{id:guid}/clips/{seed:int}", (HttpContext ctx, Guid id, int seed, ReadClipSound service) => SendAsync(ctx, service, new ClipChoice(id, seed)));
        app.MapGet("/studio/chapters/{id:guid}/play", (HttpContext ctx, Guid id, ReadPlayFile service) => SendAsync(ctx, service, id));
    }

    private static async Task SendAsync<TIn>(HttpContext ctx, Service<TIn, SoundFile> service, TIn input)
    {
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        var read = Cookies.ReadSession(ctx.RequestServices.GetRequiredService<AppId>(), ctx.Request);
        await scope.ResolveCallerAsync(read.Value, ctx.RequestAborted);
        var found = await scope.Run(service, input, ctx.RequestAborted);
        await scope.Sql.ReleaseAsync();                  // a long download holds no connection
        ctx.Response.Headers.CacheControl = "private, no-cache";
        if (!found.Ok) { ctx.Response.StatusCode = found.Error!.Status; return; }
        // "Download" of an audio play: the same file, kept under the chapter's title
        var download = ctx.Request.Query.ContainsKey("download") ? found.Value.Name : null;
        await Results.File(found.Value.Path, found.Value.ContentType, download, enableRangeProcessing: true).ExecuteAsync(ctx);
    }
}
