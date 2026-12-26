using System.Globalization;
using System.Text.RegularExpressions;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Reacao.Interop.Ifc;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Seções e materiais de partida da proposta pela planta IFC. Viga retangular de concreto ("Ret bxh") fica com a largura da
/// parede embaixo, quando cabe, sem passar de b e sem ficar abaixo de 12 cm (ABNT NBR 6118:2023, item 13.2.2).
/// </summary>
public sealed record IfcStructureChoice(string Column, string Beam, string Material, double SlabThickness, string SlabMaterial)
{
    /// <summary>Concreto armado: pilar 20×40, viga 15×40 (largura pela parede), laje maciça de 12 cm, C25.</summary>
    public static IfcStructureChoice Concrete { get; } = new("Ret 20x40", "Ret 15x40", "C25", 0.12, "C25");

    /// <summary>Aço (padrões do gerador de prédio, PR #1203): pilar W 360 x 32,9 e viga W 360 x 44,6 em A572-50; laje de 12 cm em C25.</summary>
    public static IfcStructureChoice Steel { get; } = new("W 360 x 32,9", "W 360 x 44,6", "ASTM A572 Grau 50", 0.12, "C25");

    /// <summary>Seção da viga sobre parede de espessura <paramref name="wall"/> (m).</summary>
    public string BeamOn(double wall)
    {
        var m = Regex.Match(Beam, @"^Ret (\d+)x(\d+)$");
        if (!m.Success || !(wall > 0))
            return Beam;
        var b = Math.Clamp((int)Math.Floor(wall * 100 + 1e-6), 12, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
        return $"Ret {b}x{m.Groups[2].Value}";
    }
}

/// <summary>
/// Proposta de pilares, vigas e lajes pela planta do IFC de arquitetura (<see cref="IfcStructureLayout"/>), como as do
/// assistente: cada item é aprovado ou recusado pelo usuário, e nada entra no modelo antes disso. A seção e o material são
/// os de <see cref="IfcStructureChoice"/> (a tela pode trocar depois e o dimensionamento confere).
/// </summary>
public static class IfcStructureProposal
{
    /// <summary>Nome de quem propõe, no registro da sessão.</summary>
    public const string Client = "planta IFC";

    /// <summary>
    /// Operações da proposta: pilares, vigas, lajes e o apoio na base dos pilares mais baixos. Barras que já existem no
    /// modelo (mesmos nós nas duas pontas) ficam fora.
    /// </summary>
    public static IReadOnlyList<ProposalOperation> Operations(ModelDocument d, IfcStructureLayout layout, IfcStructureChoice choice,
        string support = "engaste") => Build(d, layout, choice, preSize: false, support: support).Operations;

    /// <summary>
    /// Operações e, para cada uma, o pavimento e o tipo (<c>pilar</c>, <c>viga</c>, <c>laje</c> ou <c>apoio</c>), para a tela
    /// aprovar por pavimento e por tipo. Com <paramref name="preSize"/> e material de concreto (<c>Cnn</c>), cada peça sai
    /// pré-dimensionada por <see cref="PreDesign"/> (vigas pelo vão, pilares pela área de influência e pelos pavimentos acima,
    /// lajes pelos vãos), no lugar das seções fixas de <paramref name="choice"/>; em aço ficam as seções fixas.
    /// </summary>
    public static (IReadOnlyList<ProposalOperation> Operations, IReadOnlyList<(string Storey, string Kind)> Items) Build(ModelDocument d,
        IfcStructureLayout layout, IfcStructureChoice choice, bool preSize, bool slabs = true, string support = "engaste")
    {
        bool Exists(Vec3 a, Vec3 b) => DrawEdits.NodeAt(d, a) is { } na && DrawEdits.NodeAt(d, b) is { } nb && d.Members.Values.Any(m =>
            (m.Start.Id == na.Id && m.End.Id == nb.Id) || (m.Start.Id == nb.Id && m.End.Id == na.Id));
        var fck = preSize && Regex.Match(choice.Material, @"^C(\d+)$") is { Success: true } mf
            ? double.Parse(mf.Groups[1].Value, CultureInfo.InvariantCulture) : (double?)null;
        var ops = new List<ProposalOperation>();
        var items = new List<(string, string)>();
        foreach (var c in layout.Columns.Where(c => !Exists(new(c.X, c.Y, c.Bottom), new(c.X, c.Y, c.Top))))
        {
            ops.Add(new AddMemberOp(c.X, c.Y, c.Bottom, c.X, c.Y, c.Top, fck is { } f ? ColumnSection(layout, c, f) : choice.Column, choice.Material, Funcao: "pilar"));
            items.Add((c.Storey, "pilar"));
        }

        foreach (var b in layout.Beams.SelectMany(b => Split(layout, b)).Where(b => !Exists(new(b.X1, b.Y1, b.Z), new(b.X2, b.Y2, b.Z))))
        {
            ops.Add(new AddMemberOp(b.X1, b.Y1, b.Z, b.X2, b.Y2, b.Z, fck is null ? choice.BeamOn(b.WallThickness) : BeamSection(layout, b),
                choice.Material, Funcao: "viga"));
            items.Add((b.Storey, "viga"));
        }

        var top = layout.Slabs.Select(s => s.Z).DefaultIfEmpty(0).Max();
        foreach (var s in slabs ? layout.Slabs : [])
        {
            var h = fck is null ? choice.SlabThickness : PreDesign.Slab(s.ShortSpan, s.LongSpan, fixedEdges: 0, roof: s.Z >= top - 1e-6);
            ops.Add(new PlateOp(s.Outline.Select(p => new[] { p.X, p.Y, s.Z }).ToList(), h, choice.SlabMaterial));
            items.Add((s.Storey, "laje"));
        }

        if (layout.Columns.Count > 0)
        {
            // Apoio em todo pé de pilar que não nasce em outro pilar nem em viga: no IFC o piso nem sempre é um só (no Duplex,
            // pilar com base a 0 ficava solto porque outro descia mais e só o mais baixo recebia apoio).
            var bases = layout.Columns.Where(c => !layout.Columns.Any(o => Math.Abs(o.Top - c.Bottom) < Near && Math.Abs(o.X - c.X) < Near && Math.Abs(o.Y - c.Y) < Near)
                && !layout.Beams.Any(b => Math.Abs(b.Z - c.Bottom) < Near && OnOutline([(b.X1, b.Y1), (b.X2, b.Y2)], (c.X, c.Y)))).ToList();
            if (bases.Count > 0)
            {
                ops.Add(new SetSupportOp(bases.Select(c => new[] { c.X, c.Y, c.Bottom }).ToList(), support));
                items.Add((bases.MinBy(c => c.Bottom)!.Storey, "apoio"));
            }
        }

        return (ops, items);
    }

    private const double Near = 0.05;

    private static string Ret(double b, double h) => FormattableString.Invariant($"Ret {Math.Round(b * 100):0}x{Math.Round(h * 100):0}");

    /// <summary>
    /// Viga pelo vão, com a largura da parede (12 cm no mínimo). Periférica quando só uma laje proposta encosta nela; nenhuma
    /// apoia outra, porque a planta põe pilar nas duas pontas de toda viga.
    /// </summary>
    private static string BeamSection(IfcStructureLayout layout, IfcProposedBeam b)
    {
        var mid = ((b.X1 + b.X2) / 2, (b.Y1 + b.Y2) / 2);
        var sides = layout.Slabs.Count(s => Math.Abs(s.Z - b.Z) < Near && OnOutline(s.Outline, mid));
        var (w, h) = PreDesign.Beam(b.Length, peripheral: sides <= 1, carriesBeams: false, width: b.WallThickness > 0 ? b.WallThickness : null);
        // shortcut: piso prático de 30 cm (a fonte e a NBR 6118 não fixam altura mínima de viga; trecho curto entre pilares
        // próximos dava 5 cm, sem altura útil); trocar se o Concreto definir um mínimo.
        return Ret(w, Math.Max(h, 0.30));
    }

    /// <summary>
    /// Pilar pela área de influência no topo (parte de cada laje proposta que tem canto nele, pelo número de cantos; sem laje,
    /// metade das vigas que chegam nele em cada direção), pelos pilares acima na mesma prumada e pela posição: canto com até
    /// duas vigas em L, extremidade com três (ou duas alinhadas) e intermediário com quatro ou mais.
    /// </summary>
    private static string ColumnSection(IfcStructureLayout layout, IfcProposedColumn c, double fck)
    {
        bool At(double x, double y) => Math.Abs(x - c.X) < Near && Math.Abs(y - c.Y) < Near;
        var beams = layout.Beams.Where(b => Math.Abs(b.Z - c.Top) < Near && (At(b.X1, b.Y1) || At(b.X2, b.Y2))).ToList();
        var area = layout.Slabs.Where(s => Math.Abs(s.Z - c.Top) < Near && s.Outline.Any(p => At(p.X, p.Y)))
            .Sum(s => Area(s.Outline) / s.Outline.Count);
        if (!(area > 0))
        {
            var half = beams.Sum(b => b.Length / 2) / 2;
            area = Math.Max(half * half, 1.0);
        }

        var directions = beams.Select(b => At(b.X1, b.Y1) ? Math.Atan2(b.Y2 - b.Y1, b.X2 - b.X1) : Math.Atan2(b.Y1 - b.Y2, b.X1 - b.X2)).ToList();
        var position = directions.Count >= 4 ? ColumnPosition.Interior
            : directions.Count == 3 || (directions.Count == 2 && Math.Abs(Math.Abs(directions[0] - directions[1]) - Math.PI) < 0.1) ? ColumnPosition.Edge
            : ColumnPosition.Corner;
        var above = layout.Columns.Count(o => o != c && Math.Abs(o.X - c.X) < Near && Math.Abs(o.Y - c.Y) < Near && o.Bottom >= c.Top - Near);
        var (w, h) = PreDesign.Column(area, above, fck, position);
        return Ret(w, h);
    }

    /// <summary>
    /// Viga partida onde nasce um pilar no meio dela (pilar de cima que não cai sobre outro): sem o nó, o pilar ficava solto
    /// em cima da viga.
    /// </summary>
    private static IEnumerable<IfcProposedBeam> Split(IfcStructureLayout layout, IfcProposedBeam b)
    {
        var (dx, dy) = (b.X2 - b.X1, b.Y2 - b.Y1);
        var len = b.Length;
        var cuts = layout.Columns.Where(c => Math.Abs(c.Bottom - b.Z) < Near)
            .Select(c => (T: ((c.X - b.X1) * dx + (c.Y - b.Y1) * dy) / (len * len), c))
            .Where(p => p.T * len > Near && (1 - p.T) * len > Near
                && double.Hypot(b.X1 + p.T * dx - p.c.X, b.Y1 + p.T * dy - p.c.Y) < Near)
            .Select(p => p.T).Distinct().Order().ToList();
        var start = 0.0;
        foreach (var t in cuts.Append(1.0))
        {
            yield return b with { X1 = b.X1 + start * dx, Y1 = b.Y1 + start * dy, X2 = b.X1 + t * dx, Y2 = b.Y1 + t * dy };
            start = t;
        }
    }

    private static bool OnOutline(IReadOnlyList<(double X, double Y)> outline, (double X, double Y) p)
    {
        for (var i = 0; i < outline.Count; i++)
        {
            var (a, b) = (outline[i], outline[(i + 1) % outline.Count]);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var len2 = dx * dx + dy * dy;
            if (len2 <= 0)
                continue;
            var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
            if (double.Hypot(a.X + t * dx - p.X, a.Y + t * dy - p.Y) < Near)
                return true;
        }

        return false;
    }

    private static double Area(IReadOnlyList<(double X, double Y)> o) =>
        Math.Abs(Enumerable.Range(0, o.Count).Sum(i => o[i].X * o[(i + 1) % o.Count].Y - o[(i + 1) % o.Count].X * o[i].Y)) / 2;
}
