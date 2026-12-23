using Base.Core;
using Base.Service;

namespace NovelStudio.Studio;

/// <summary>The download of the program on the PC for the administrator's browser: the session of the person, then the service that looks for the file (SEC-03). The program itself asks at the door.</summary>
public static class ProgramRoutes
{
    public const string Download = "/settings/worker/program";

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet(Download, async (HttpContext ctx, ReadProgramDownload service) =>
        {
            var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
            scope.Enter();
            var read = Cookies.ReadSession(ctx.RequestServices.GetRequiredService<AppId>(), ctx.Request);
            await scope.ResolveCallerAsync(read.Value, ctx.RequestAborted);
            var found = await scope.Run(service, default, ctx.RequestAborted);
            await scope.Sql.ReleaseAsync();                  // a long download holds no connection
            ctx.Response.Headers.CacheControl = "private, no-cache";
            if (!found.Ok) { ctx.Response.StatusCode = found.Error!.Status; return; }
            var name = SpeakerProgram.FileName(ctx.Request.Host.Host, ctx.Request.Host.Port, ctx.Request.IsHttps);
            await Results.File(found.Value.Path, "application/octet-stream", name, enableRangeProcessing: true).ExecuteAsync(ctx);
        });
}
