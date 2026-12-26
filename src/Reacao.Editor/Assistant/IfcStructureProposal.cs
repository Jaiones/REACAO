using System.Globalization;
using System.Text.RegularExpressions;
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
        string support = "engaste")
    {
        bool Exists(Vec3 a, Vec3 b) => DrawEdits.NodeAt(d, a) is { } na && DrawEdits.NodeAt(d, b) is { } nb && d.Members.Values.Any(m =>
            (m.Start.Id == na.Id && m.End.Id == nb.Id) || (m.Start.Id == nb.Id && m.End.Id == na.Id));
        var ops = new List<ProposalOperation>();
        foreach (var c in layout.Columns.Where(c => !Exists(new(c.X, c.Y, c.Bottom), new(c.X, c.Y, c.Top))))
            ops.Add(new AddMemberOp(c.X, c.Y, c.Bottom, c.X, c.Y, c.Top, choice.Column, choice.Material, Funcao: "pilar"));
        foreach (var b in layout.Beams.Where(b => !Exists(new(b.X1, b.Y1, b.Z), new(b.X2, b.Y2, b.Z))))
            ops.Add(new AddMemberOp(b.X1, b.Y1, b.Z, b.X2, b.Y2, b.Z, choice.BeamOn(b.WallThickness), choice.Material, Funcao: "viga"));
        foreach (var s in layout.Slabs)
            ops.Add(new PlateOp(s.Outline.Select(p => new[] { p.X, p.Y, s.Z }).ToList(), choice.SlabThickness, choice.SlabMaterial));
        if (layout.Columns.Count > 0)
        {
            var low = layout.Columns.Min(c => c.Bottom);
            ops.Add(new SetSupportOp(layout.Columns.Where(c => c.Bottom == low).Select(c => new[] { c.X, c.Y, c.Bottom }).ToList(), support));
        }

        return ops;
    }
}
