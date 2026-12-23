using System.Globalization;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Core;
using Base.Ui;
using Base.Web;
using Base.Web.Door;

namespace NovelStudio.Studio;

/// <summary>
/// The consent page of the speaking program (docs/PROGRAM.md): "may this PC speak?", with the name of the PC and no address. STOPGAP FOR BASE (C-14): base's <c>/connect</c> shows an address and a return path, which says nothing to a person
/// when the asking app is a program on their own PC; it goes when base has a consent page for programs. Only the page is ours: the checks (<see cref="ConnectRules"/>), the grant (<see cref="GrantConnect"/>), its confirmation and the
/// exchange are base's. It takes less than <c>/connect</c> does: the return address of the program and the one right <c>speak</c>, nothing else.
/// </summary>
[Page("/settings/worker/connect", BasePermissions.Settings, MaxBody = 4096, BounceCrossSite = true, NeverFramed = true)]
public sealed partial class SpeakerConnectPage(GrantConnect grant, DenyConnect deny, ConnectOptions options, BaseAppOptions app) : Page
{
    public const int FirstPort = 47800, LastPort = 48799;

    private ConnectRequest? _request;
    private string _here = "/settings/worker/connect";

    [GeneratedRegex(@"\Ahttp://127\.0\.0\.1:([0-9]{5})/back\z")]
    private static partial Regex Back();

    // base's rules first, then ours on the words as they stand in the address; null: not a link of the program
    private ConnectRequest? Read(PageContext c)
    {
        if (ConnectRules.IssProblem(ConnectRules.OriginOf(c.Origin)) is not null) return null;        // plain http from a host that is not this machine
        if (c.QueryAll("newKey").Length > 0 || c.QueryAll("client_id").Length > 0 || c.QueryOnce("want") != Speakers.Scope) return null;
        var back = Back().Match(c.QueryOnce("return") ?? "");
        if (!back.Success || int.Parse(back.Groups[1].Value, CultureInfo.InvariantCulture) is < FirstPort or > LastPort) return null;
        var (request, _) = ConnectRules.CheckRequest(options, c.QueryOnce);
        return request is { GivenName: not null } ? request : null;
    }

    // "Novel Studio (PC)" is what the program calls itself: the PC is what stands in the brackets
    private static string PcName(string given)
    {
        var open = given.IndexOf('(');
        return open >= 0 && given.EndsWith(')') && given[(open + 1)..^1].Trim() is { Length: > 0 } inside ? inside : given;
    }

    public override ValueTask Load(PageContext c)
    {
        (_here, _request) = (c.Here, Read(c));
        if (_request is null) c.Respond(StatusCodes.Status400BadRequest);
        return default;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        (_here, _request) = (c.Here, Read(c));
        if (_request is null) return PageResult.Render(StatusCodes.Status400BadRequest);
        if (ConnectRules.OriginOf(c.Origin) is not { } iss) return PageResult.Fail(Error.Invalid("invalid", "The address of this app is not valid."));
        switch (form.Get("do"))
        {
            case "deny":
                var denied = await c.Run(deny, _request);
                if (!denied.Ok) return PageResult.Fail(denied.Error!);
                return PageResult.GoOn(ConnectRules.WithQuery(_request.Return, ("error", "access_denied"), ("state", _request.State), ("iss", iss)));

            case "allow":
                // the return address is fixed to /back above, so a PC that was connected before may be connected again without a question about it
                var done = await c.Run(grant, new ConnectGrantInput(_request, [Speakers.Scope], ReplaceReturn: true, iss));
                if (!done.Ok) return PageResult.From(done.Error!);
                return PageResult.GoOn(ConnectRules.WithQuery(_request.Return, ("code", done.Value.Code), ("state", _request.State), ("iss", iss)));

            default:
                return PageResult.Fail(Error.Invalid("invalid", "This page takes no such step."));
        }
    }

    public override void Define(PageBody page)
    {
        // the frame of the door: one card, no menu and no banner of the guided setup
        page.Title("speaker.connect.title").Door();
        List<IComponent> body = _request is null
            ? [Notice.Warn("speaker.connect.bad")]
            :
            [
                new El(Tag.H2, new T("speaker.connect.question")).Class("ct"),
                new El(Tag.P, new El(Tag.Strong, new Text(PcName(_request.GivenName!)))),
                new Muted("speaker.connect.text"),
                new Form(_here,
                    new Button("speaker.connect.allow", ButtonKind.Primary) { Name = "do", Value = "allow", Wide = true },
                    new Button("speaker.connect.deny", ButtonKind.Quiet) { Name = "do", Value = "deny", Wide = true }) { Confirms = "connect.grant", Layout = "auth-form" },
                new Muted("speaker.connect.unasked"),
            ];
        page.Add(new AuthCard(AppMark.Of(app), "speaker.connect.title", null, Form.Problem, 0, 0, [.. body]));
    }
}
