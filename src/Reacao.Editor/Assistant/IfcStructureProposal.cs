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
/// <param name="PreDesign">Concreto: seções pelo vão e pela carga estimada (<see cref="Codes.Concrete.PreDesign"/>) em vez das fixas.</param>
public sealed record IfcStructureChoice(string Column, string Beam, string Material, double SlabThickness, string SlabMaterial, bool PreDesign = false)
{
    /// <summary>Concreto armado pré-dimensionado pelo vão e pela carga (fixas de reserva: pilar 20×40, viga 15×40, laje de 12 cm), C25.</summary>
    public static IfcStructureChoice Concrete { get; } = new("Ret 20x40", "Ret 15x40", "C25", 0.12, "C25", PreDesign: true);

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
        string support = "engaste")
    {
        bool Exists(Vec3 a, Vec3 b) => DrawEdits.NodeAt(d, a) is { } na && DrawEdits.NodeAt(d, b) is { } nb && d.Members.Values.Any(m =>
            (m.Start.Id == na.Id && m.End.Id == nb.Id) || (m.Start.Id == nb.Id && m.End.Id == na.Id));
        var ops = new List<ProposalOperation>();
        var sized = choice.PreDesign ? Sizing.From(layout, choice.Material) : null;
        foreach (var c in layout.Columns.Where(c => !Exists(new(c.X, c.Y, c.Bottom), new(c.X, c.Y, c.Top))))
            ops.Add(new AddMemberOp(c.X, c.Y, c.Bottom, c.X, c.Y, c.Top, sized?.Column(c) ?? choice.Column, choice.Material, Funcao: "pilar"));
        foreach (var b in layout.Beams.Where(b => !Exists(new(b.X1, b.Y1, b.Z), new(b.X2, b.Y2, b.Z))))
            ops.Add(new AddMemberOp(b.X1, b.Y1, b.Z, b.X2, b.Y2, b.Z, sized?.Beam(b) ?? choice.BeamOn(b.WallThickness), choice.Material, Funcao: "viga"));
        foreach (var s in layout.Slabs)
            ops.Add(new PlateOp(s.Outline.Select(p => new[] { p.X, p.Y, s.Z }).ToList(), sized?.Slab(s) ?? choice.SlabThickness, choice.SlabMaterial));
        if (layout.Columns.Count > 0)
        {
            var low = layout.Columns.Min(c => c.Bottom);
            ops.Add(new SetSupportOp(layout.Columns.Where(c => c.Bottom == low).Select(c => new[] { c.X, c.Y, c.Bottom }).ToList(), support));
        }

        return ops;
    }
}

/// <summary>
/// Pré-dimensionamento da proposta pela API da frente Concreto (<see cref="PreDesign"/>), com o que a planta dá: vão da
/// viga e espessura da parede; área de influência do pilar como a soma, nas lajes que têm o pilar no contorno, da área da
/// laje dividida pelos pilares do contorno; pavimentos acima pelos pilares na mesma prumada; posição pelo número de lajes
/// em volta (3 ou mais interno, 2 de borda, até 1 de canto); laje pelos dois vãos, apoiada nas quatro bordas (sem
/// engaste), cobertura no último pavimento. Seção que não sai (pilar sem laje em volta) fica com a fixa.
/// </summary>
internal sealed class Sizing
{
    private const double Tol = 0.05;
    private readonly IfcStructureLayout _layout;
    private readonly double _fck;
    private readonly double _top;

    private Sizing(IfcStructureLayout layout, double fck)
    {
        (_layout, _fck) = (layout, fck);
        _top = layout.Slabs.Select(s => s.Z).DefaultIfEmpty(0).Max();
    }

    /// <summary>Nulo quando o material não é concreto de classe conhecida (C20, C25...).</summary>
    public static Sizing? From(IfcStructureLayout layout, string material) =>
        Regex.Match(material.Trim(), @"^[Cc]\s*(\d+)") is { Success: true } m ? new Sizing(layout, double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)) : null;

    public string Beam(IfcProposedBeam b)
    {
        var slabs = _layout.Slabs.Count(s => s.Z == b.Z && OnOutline(s, (b.X1 + b.X2) / 2, (b.Y1 + b.Y2) / 2));
        // apoia outra viga: a ponta de outra viga cai no meio desta (sem pilar ali, senão a viga é dividida no pilar)
        var carries = _layout.Beams.Any(o => o != b && o.Z == b.Z && (Mid(o.X1, o.Y1, b) || Mid(o.X2, o.Y2, b)));
        var (w, h) = PreDesign.Beam(b.Length, peripheral: slabs < 2, carriesBeams: carries, width: b.WallThickness > 0 ? Math.Floor(b.WallThickness * 100 + 1e-6) / 100 : null);
        // shortcut: piso de 25 cm para viga curta (a fonte não dá mínimo e a verificação recusa h muito baixo); trocar pelo mínimo do PreDesign quando a frente Concreto puser
        return Ret(w, Math.Max(h, 0.25));
    }

    public string? Column(IfcProposedColumn c)
    {
        var around = _layout.Slabs.Where(s => s.Z == c.Top && OnOutline(s, c.X, c.Y)).ToList();
        if (around.Count == 0)
            return null;
        var area = around.Sum(s => Area(s) / Math.Max(1, _layout.Columns.Count(o => o.Top == s.Z && OnOutline(s, o.X, o.Y))));
        var above = _layout.Columns.Count(o => o.Bottom > c.Bottom + Tol && Math.Abs(o.X - c.X) < Tol && Math.Abs(o.Y - c.Y) < Tol);
        var position = around.Count >= 3 ? ColumnPosition.Interior : around.Count == 2 ? ColumnPosition.Edge : ColumnPosition.Corner;
        var (w, h) = PreDesign.Column(area, above, _fck, position);
        return Ret(w, h);
    }

    public double Slab(IfcProposedSlab s) => PreDesign.Slab(s.ShortSpan, s.LongSpan, fixedEdges: 0, roof: s.Z >= _top - Tol);

    private static string Ret(double b, double h) =>
        $"Ret {Math.Round(b * 100).ToString(CultureInfo.InvariantCulture)}x{Math.Round(h * 100).ToString(CultureInfo.InvariantCulture)}";

    private static bool Mid(double x, double y, IfcProposedBeam b)
    {
        var (ux, uy) = ((b.X2 - b.X1) / b.Length, (b.Y2 - b.Y1) / b.Length);
        var s = (x - b.X1) * ux + (y - b.Y1) * uy;
        return s > Tol && s < b.Length - Tol && Math.Abs(-(x - b.X1) * uy + (y - b.Y1) * ux) < Tol;
    }

    private static bool OnOutline(IfcProposedSlab s, double x, double y) =>
        s.Outline.Select((p, k) => (A: p, B: s.Outline[(k + 1) % s.Outline.Count])).Any(e =>
        {
            var (dx, dy) = (e.B.X - e.A.X, e.B.Y - e.A.Y);
            var len = Math.Sqrt(dx * dx + dy * dy);
            var t = ((x - e.A.X) * dx + (y - e.A.Y) * dy) / (len * len);
            return t > -Tol / len && t < 1 + Tol / len && Math.Abs(-(x - e.A.X) * dy + (y - e.A.Y) * dx) / len < Tol;
        });

    private static double Area(IfcProposedSlab s) =>
        Math.Abs(s.Outline.Select((p, k) => p.X * s.Outline[(k + 1) % s.Outline.Count].Y - s.Outline[(k + 1) % s.Outline.Count].X * p.Y).Sum() / 2);
}
