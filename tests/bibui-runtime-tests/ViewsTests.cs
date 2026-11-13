using Bibui.Commands;
using Bibui.Core;
using Bibui.Core.Runtime;
using Bibui.Views;
using EvalValue = Bibui.Commands.Value;   // Program has local functions named Value and V

/// <summary>Bibui.Views' drawers, laid out: where a value's parts land.</summary>
static class ViewsTests
{
    public readonly record struct Ctx;

    const float Pitch = 28f;   // UIView's row

    static void Near(float expected, float actual, string message)
    {
        if (Math.Abs(expected - actual) > 0.5f) throw new Exception($"{message}: expected {expected} but got {actual}");
    }

    // A list of numbers, and a thing whose parts are lists by name (a: three, b: one).
    static readonly EvalType Numbers = new()
    {
        Name = "numbers", Kind = EvalKind.Parts,
        Count = (in EvalValue of) => ((long[])of.Holder!).Length,
        Index = (in EvalValue of, in EvalValue at) => EvalValue.Of(((long[])of.Holder!)[at.AsInt]),
    };
    static readonly string[] Names = ["a", "b"];
    static readonly long[][] Lists = [[1, 2, 3], [4]];
    static readonly EvalType Thing = new()
    {
        Name = "thing", Kind = EvalKind.Parts, Fields = Names,
        PartName = i => Names[i],
        Count = (in EvalValue _) => Names.Length,
        Index = (in EvalValue _, in EvalValue at) => new EvalValue(Numbers, 0, 0, 0, Lists[at.AsInt]),
        Member = (in EvalValue _, string name) => Array.IndexOf(Names, name) is var i and >= 0 ? new EvalValue(Numbers, 0, 0, 0, Lists[i]) : EvalValue.None,
    };

    public static void Register(Action<string, Action> run)
    {
        run("UIView.Fit: in a column as high as what it holds, a thing's lists are tables as high as their rows, one under another", () =>
        {
            var runtime = BibuiRuntime.Create();
            var ctx = new EvalContext();
            var model = new Model<Ctx>((_, _, in _, _) => { });
            var drawers = new Dictionary<string, UiDrawer<Ctx>>
            {
                [Bibui.Commands.Lenses.Text.Name] = UIView<Ctx>.PlainDrawer,
                [Bibui.Commands.Lenses.Fields.Name] = UIView<Ctx>.FieldsDrawer,
                [Bibui.Commands.Lenses.Table.Name] = UIView<Ctx>.TableDrawer,
            };
            var view = UIView<Ctx>.Make(runtime, ctx, ModelEval.MakeEvalTypes(Schemas.Make()), drawers, model, new ViewStates());
            view.Fit = true;
            var thing = new EvalValue(Thing, 0, 0, 0, null);
            runtime.SetBuild(() =>
            {
                UIView<Ctx>.BeginFrame(view, runtime.FrameCount);
                var page = runtime.BeginParent(runtime.Column().Sized(Size.Fill, Size.Fill));
                // a transcript's row: as high as what it holds
                var row = runtime.BeginParent(runtime.Column().Sized(Size.Fill, Size.Fit));
                UIView<Ctx>.Draw(view, thing, "v", Size.Fill);
                runtime.EndParent(row);
                runtime.EndParent(page);
            });
            runtime.Step();
            runtime.Step();

            var a = (Box)Bibui.Testing.Nodes.FindById(runtime.Root, "v/a/rows")!;
            var b = Bibui.Testing.Nodes.FindById(runtime.Root, "v/b/name/text")!;
            var bRows = (Box)Bibui.Testing.Nodes.FindById(runtime.Root, "v/b/rows")!;
            Near(3 * Pitch, a.Extent.Y, "a's rows: three, a row each");
            Near(Pitch, bRows.Extent.Y, "b's rows: one");
            if (b.Rect.Y < a.Rect.Y + a.Extent.Y - 0.5f)
                throw new Exception($"b's name at {b.Rect.Y} is over a's rows, which end at {a.Rect.Y + a.Extent.Y}");
        });
    }
}
