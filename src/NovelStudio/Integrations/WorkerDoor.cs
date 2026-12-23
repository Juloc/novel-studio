using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Web;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>
/// The door of the program on the PC, <c>/api/worker/v1</c> (SEC-07): it proves itself with the key of a connected app that holds the right <c>speak</c> (docs/PROGRAM.md); no session, no cookie. The routes only read the request and write the answer,
/// what they do is in the services.
/// </summary>
public static class WorkerDoor
{
    public const string Prefix = "/api/worker/v1";

    private const int MostJsonBytes = 1_000_000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static ApiDoor Door => new(Prefix, CheckAsync, PutTaskFile.MostMixBytes);

    private static async ValueTask<bool> CheckAsync(HttpContext ctx)
    {
        if (!await ctx.RequestServices.GetRequiredService<ConnectedApps>().PassAsync(ctx, Speakers.Scope)) return false;
        await Speakers.SeenAsync(ctx.RequestServices.GetRequiredService<NpgsqlDataSource>(), ConnectedApps.Current(ctx)!.Id, ctx.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow(), ctx.RequestAborted);
        return true;
    }

    private static readonly Error NoProgram = Error.NotFound("no_program", "This build of the app carries no program.");

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost(Prefix + "/tasks/take", async (HttpContext ctx, TakeTask service) =>
        {
            if (await BodyAsync<TakeRequest>(ctx) is not { } input) return;
            var taken = await RunAsync(ctx, service, input with { App = ConnectedApps.Current(ctx)!.Id });
            if (!taken.Ok) await RefuseAsync(ctx, taken.Error!);
            else if (taken.Value is null) ctx.Response.StatusCode = StatusCodes.Status204NoContent;
            else await ctx.Response.WriteAsJsonAsync(taken.Value, Json, ctx.RequestAborted);
        });
        app.MapPost(Prefix + "/tasks/{id:guid}/alive", async (HttpContext ctx, Guid id, KeepTask service) => await NoContentAsync(ctx, await RunAsync(ctx, service, id)));
        app.MapPost(Prefix + "/tasks/{id:guid}/done", async (HttpContext ctx, Guid id, FinishTask service) =>
        {
            if (await BodyAsync<JsonElement?>(ctx) is not { } body) return;
            var output = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("output", out var o) ? o : default;
            await NoContentAsync(ctx, await RunAsync(ctx, service, new DoneRequest(id, output)));
        });
        app.MapPost(Prefix + "/tasks/{id:guid}/failed", async (HttpContext ctx, Guid id, FailTask service) =>
        {
            if (await BodyAsync<FailedRequest>(ctx) is not { } input) return;
            await NoContentAsync(ctx, await RunAsync(ctx, service, input with { Task = id }));
        });
        app.MapPut(Prefix + "/tasks/{id:guid}/files/{name}", async (HttpContext ctx, Guid id, string name, PutTaskFile service) =>
        {
            try
            {
                await NoContentAsync(ctx, await RunAsync(ctx, service, new TaskFile(id, name, ctx.Request.ContentType, ctx.Request.ContentLength, ctx.Request.Body)));
            }
            catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                await RefuseAsync(ctx, new Error(ErrorKind.TooLarge, "too_large", "The file is too large."));
            }
        });
        app.MapPost(Prefix + "/state", async (HttpContext ctx, PutSpeakerState service) =>
        {
            if (await BodyAsync<SpeakerReport>(ctx) is not { } input) return;
            await NoContentAsync(ctx, await RunAsync(ctx, service, input with { App = ConnectedApps.Current(ctx)!.Id }));
        });
        app.MapGet(Prefix + "/now", async (HttpContext ctx, ReadNow service) =>
        {
            var found = await RunAsync(ctx, service, ConnectedApps.Current(ctx)!.Id);
            if (!found.Ok) await RefuseAsync(ctx, found.Error!);
            else await ctx.Response.WriteAsJsonAsync(found.Value, Json, ctx.RequestAborted);
        });
        app.MapPost(Prefix + "/first", async (HttpContext ctx, MoveFirst service) =>
        {
            if (await BodyAsync<FirstRequest>(ctx) is not { } input) return;
            await NoContentAsync(ctx, await RunAsync(ctx, service, input with { App = ConnectedApps.Current(ctx)!.Id }));
        });
        app.MapGet(Prefix + "/program", async (HttpContext ctx, SpeakerProgram program, AppInfo info) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            if (await program.ReadAsync(ctx.RequestAborted) is not { } data) await RefuseAsync(ctx, NoProgram);
            else await ctx.Response.WriteAsJsonAsync(new { version = info.Version, sha256 = data.Sha256, size = data.Size }, Json, ctx.RequestAborted);
        });
        app.MapGet(Prefix + "/program/file", async (HttpContext ctx, SpeakerProgram program) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            if (await program.ReadAsync(ctx.RequestAborted) is not { } data) await RefuseAsync(ctx, NoProgram);
            else await Results.File(data.Path, "application/octet-stream", enableRangeProcessing: true).ExecuteAsync(ctx);
        });
        app.MapGet(Prefix + "/sounds/{hash}", async (HttpContext ctx, string hash, ReadWorkerSound service) =>
        {
            var found = await RunAsync(ctx, service, hash);
            if (!found.Ok) await RefuseAsync(ctx, found.Error!);
            else await Results.File(found.Value.Path, found.Value.ContentType).ExecuteAsync(ctx);
        });
    }

    private static ValueTask<Result<TOut>> RunAsync<TIn, TOut>(HttpContext ctx, Service<TIn, TOut> service, TIn input)
    {
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        ctx.Response.Headers.CacheControl = "no-store";
        return scope.Run(service, input, ctx.RequestAborted);
    }

    // a small JSON body; null when it was refused (the answer is written)
    private static async Task<T?> BodyAsync<T>(HttpContext ctx)
    {
        if (!(ctx.Request.ContentLength > MostJsonBytes))
        {
            try
            {
                if (await JsonSerializer.DeserializeAsync<T>(new LimitedBody(ctx.Request.Body, MostJsonBytes), Json, ctx.RequestAborted) is { } value) return value;
            }
            catch (Exception e) when (e is JsonException or BadHttpRequestException or InvalidDataException) { /* refused below */ }
        }
        await RefuseAsync(ctx, Error.Invalid("invalid", "The input is not valid JSON of the expected shape."));
        return default;
    }

    private static async Task NoContentAsync(HttpContext ctx, Result<None> result)
    {
        if (result.Ok) ctx.Response.StatusCode = StatusCodes.Status204NoContent;
        else await RefuseAsync(ctx, result.Error!);
    }

    private static Task RefuseAsync(HttpContext ctx, Error error)
    {
        ctx.Response.StatusCode = error.Status;
        return ctx.Response.WriteAsJsonAsync(new { error = error.Code, message = error.Message }, Json, ctx.RequestAborted);
    }
}
