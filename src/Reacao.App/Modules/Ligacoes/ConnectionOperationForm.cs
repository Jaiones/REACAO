using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.Localization;
using Reacao.Core.Model;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>Uma linha da árvore de operações: caixa de ligar/desligar, nome e descrição (formato 25).</summary>
public sealed partial class OperationRow(int id, string name, string text, bool enabled, Action<int, bool> toggle) : ObservableObject
{
    public int Id { get; } = id;

    public string Name { get; } = name;

    public string Text { get; } = text;

    [ObservableProperty]
    private bool _enabled = enabled;

    partial void OnEnabledChanged(bool value) => toggle(Id, value);
}

/// <summary>Um campo das propriedades da operação escolhida: texto ou lista de opções.</summary>
public sealed partial class OperationField(string key, string label, string text, IReadOnlyList<string>? choices = null, int index = 0) : ObservableObject
{
    public string Key { get; } = key;

    /// <summary>Rótulo sem a unidade: "Espessura (mm)" mostra "Espessura" e a unidade à direita do campo, como no CYPE Connect.</summary>
    public string Label { get; } = System.Text.RegularExpressions.Regex.Replace(label, @" \([^)]*\)$", "");

    public string Unit { get; } = System.Text.RegularExpressions.Regex.Match(label, @" \(([^)]*)\)$").Groups[1].Value;

    /// <summary>Título do grupo (Geral, Geometria, Posição) no primeiro campo de cada um; nulo nos outros.</summary>
    public string? Header { get; set; }

    public bool HasHeader => Header is not null;

    public IReadOnlyList<string>? Choices { get; } = choices;

    public bool IsChoice => Choices is not null;

    public bool IsText => Choices is null;

    [ObservableProperty]
    private string _text = text;

    [ObservableProperty]
    private int _index = index;
}

/// <summary>
/// Propriedades de cada operação da ligação genérica, como no painel do CYPE Connect: campos em mm, graus e listas;
/// <see cref="Apply"/> devolve a operação com os valores digitados.
/// </summary>
internal static class OperationForm
{
    /// <summary>Nome da operação: o gravado ou o tipo com o número de ordem entre as do mesmo tipo ("CHAPA2").</summary>
    public static string NameOf(ConnectionOperation op, IReadOnlyList<ConnectionOperation> all, Localizer l) =>
        !string.IsNullOrWhiteSpace(op.Name) ? op.Name!
            : l["connections.opname." + op.GetType().Name] + (all.TakeWhile(o => o != op).Count(o => o.GetType() == op.GetType()) + 1);

    private static readonly PartContact[] Contacts = Enum.GetValues<PartContact>();
    private static readonly PartSide[] Sides = Enum.GetValues<PartSide>();
    private static readonly PartFace?[] Faces = [null, .. Enum.GetValues<PartFace>().Cast<PartFace?>()];

    public static List<OperationField> Fields(ConnectionOperation op, Localizer l)
    {
        var c = l.Culture;
        string Mm(double m) => (m * 1000).ToString("0.###", c);
        string N(double x) => x.ToString("0.###", c);
        OperationField F(string key, string text) => new(key, l["connections.opfield." + key], text);
        OperationField Choice<T>(string key, IReadOnlyList<T> values, T value) =>
            new(key, l["connections.opfield." + key], "", [.. values.Select(v => l["connections.opchoice." + (v?.ToString() ?? "none")])],
                Math.Max(0, values.ToList().IndexOf(value)));
        IEnumerable<OperationField> Place(PartPlacement p) =>
        [
            Choice("against", Contacts, p.Against), Choice("face", Faces, p.Face), Choice("side", Sides, p.Side),
            F("x", Mm(p.X)), F("y", Mm(p.Y)), F("z", Mm(p.Z)), F("rot", N(p.Rotation * 180 / Math.PI)),
        ];
        IEnumerable<OperationField> Bolts(BoltGroup b) =>
        [
            F("grade", b.Grade), F("d", Mm(b.Diameter)), F("rows", b.Rows.ToString(c)), F("cols", b.Columns.ToString(c)),
            F("pitch", Mm(b.Pitch)), F("gauge", Mm(b.Gauge)), F("edge", Mm(b.EdgeDistance)), F("end", Mm(b.EndDistance)),
        ];
        var list = new List<OperationField> { F("name", op.Name ?? "") };
        list.AddRange(op switch
        {
            PlateOperation p => [F("steel", p.Steel), F("t", Mm(p.Thickness)),
                .. p.Shape == PlateShape.Rectangular ? new[] { F("width", Mm(p.Width)), F("height", Mm(p.Height)) } : [], .. Place(p.At)],
            BoltOperation b => [.. Bolts(b.Layout), .. Place(b.At)],
            AnchorOperation a => [.. Bolts(a.Layout), F("embed", Mm(a.Embedment)), .. Place(a.At)],
            WeldOperation w => [F("leg", Mm(w.Weld.Leg)), F("length", Mm(w.Weld.Length))],
            CutOperation x => [F("distance", Mm(x.Distance))],
            ExtendOperation x => [F("extend", Mm(x.Distance))],
            CopeOperation x => [F("length", Mm(x.Length)), F("depth", Mm(x.Depth))],
            HoleOperation h => [F("d", Mm(h.Diameter)), F("u", Mm(h.U)), F("v", Mm(h.V))],
            StiffenerOperation s => [F("position", Mm(s.Position)), F("t", Mm(s.Thickness)), F("chamfer", Mm(s.Chamfer)), F("steel", s.Steel),
                Choice("side", Sides, s.Side), Choice("both", [false, true], s.BothSides)],
            ConcreteBlockOperation b => [F("a", Mm(b.A)), F("b", Mm(b.B)), F("h", Mm(b.H)), F("fck", N(b.Fck / 1000))],
            _ => [],
        });

        // Grupos como no painel do CYPE Connect: Geral (nome e material), Geometria e Posição.
        list[0].Header = l["connections.opgroup.general"];
        if (list.FindIndex(f => f.Key is not ("name" or "steel" or "grade")) is var g and > 0)
            list[g].Header = l["connections.opgroup.geometry"];
        if (list.FindIndex(f => f.Key == "against") is var at and > 0)
            list[at].Header = l["connections.opgroup.position"];
        return list;
    }

    /// <summary>A operação com os campos digitados; número inválido lança <see cref="FormatException"/>.</summary>
    public static ConnectionOperation Apply(ConnectionOperation op, IReadOnlyList<OperationField> fields, Localizer l)
    {
        var by = fields.ToDictionary(f => f.Key);
        double Num(string key)
        {
            var text = by[key].Text.Trim();
            return double.TryParse(text, NumberStyles.Float, l.Culture, out var x) && double.IsFinite(x)
                || double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out x) && double.IsFinite(x)
                ? x : throw new FormatException(l.Format("connections.error.opField", by[key].Label, text));
        }

        double M(string key) => Num(key) / 1000;
        int Int(string key) => Num(key) is var x && x == Math.Floor(x) ? (int)x : throw new FormatException(l.Format("connections.error.opField", by[key].Label, by[key].Text));
        string Text(string key) => by[key].Text.Trim();
        PartPlacement Place(PartPlacement p) => p with
        {
            Against = Contacts[by["against"].Index], Face = Faces[by["face"].Index], Side = Sides[by["side"].Index],
            X = M("x"), Y = M("y"), Z = M("z"), Rotation = Num("rot") * Math.PI / 180,
        };
        BoltGroup Bolts(BoltGroup b) => b with
        {
            Diameter = M("d"), Grade = Text("grade"), Rows = Int("rows"), Columns = Int("cols"), Pitch = M("pitch"), Gauge = M("gauge"),
            EdgeDistance = M("edge"), EndDistance = M("end"),
        };
        ConnectionOperation result = op switch
        {
            PlateOperation p when p.Shape == PlateShape.Rectangular =>
                p with { Outline = PlateOperation.RectangleOutline(M("width"), M("height")), Thickness = M("t"), Steel = Text("steel"), At = Place(p.At) },
            PlateOperation p => p with { Thickness = M("t"), Steel = Text("steel"), At = Place(p.At) },
            BoltOperation b => b with { Layout = Bolts(b.Layout), At = Place(b.At) },
            AnchorOperation a => a with { Layout = Bolts(a.Layout), Embedment = M("embed"), At = Place(a.At) },
            WeldOperation w => w with { Weld = w.Weld with { Leg = M("leg"), Length = M("length") } },
            CutOperation x => x with { Distance = M("distance") },
            ExtendOperation x => x with { Distance = M("extend") },
            CopeOperation x => x with { Length = M("length"), Depth = M("depth") },
            HoleOperation h => h with { Diameter = M("d"), U = M("u"), V = M("v") },
            StiffenerOperation s => s with
            {
                Position = M("position"), Thickness = M("t"), Chamfer = M("chamfer"), Steel = Text("steel"),
                Side = Sides[by["side"].Index], BothSides = by["both"].Index == 1,
            },
            ConcreteBlockOperation b => b with { A = M("a"), B = M("b"), H = M("h"), Fck = Num("fck") * 1000 },
            _ => op,
        };
        return result with { Name = string.IsNullOrWhiteSpace(Text("name")) ? null : Text("name") };
    }
}
