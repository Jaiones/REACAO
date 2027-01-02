using System.Globalization;
using System.Text.RegularExpressions;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;
using Reacao.Interop.Ifc;

namespace Reacao.Editor.Assistant;

/// <summary>Material de parede com o peso por área de parede: as linhas da Tabela 2 da NBR 6120, um valor fixo da Tabela 3 ou concreto.</summary>
public sealed record WallMaterial(string Id, string Name)
{
    /// <summary>Linhas da tabela (espessura do bloco e revestimento por face).</summary>
    public IReadOnlyList<ComponentWeight> Rows { get; init; } = [];

    /// <summary>Peso específico (kN/m³) da parede maciça; nulo nas da tabela.</summary>
    public double? Density { get; init; }

    /// <summary>
    /// Peso (kN/m²) da parede com a espessura total <paramref name="thickness"/> (m), revestimento incluído. O bloco é o da
    /// espessura mais próxima da tabela; a mais de 1,5 cm dele, o peso do bloco cresce ou cai na proporção da espessura.
    /// </summary>
    /// <summary>
    /// Item da biblioteca de cargas da linha da tabela usada em <see cref="Weight"/>, quando o peso é o dela (bloco da espessura
    /// da tabela, com a linha do revestimento); nulo no concreto, no bloco fora da tabela e sem a linha revestida.
    /// </summary>
    public string? Item(double thickness, int coating)
    {
        if (Density is not null)
            return null;
        if (Rows[0].Thickness is null)
            return "nbr6120:componente:" + Rows[0].Id;
        var block = Math.Max(thickness * 100 - 2 * coating, 1);
        var bare = Rows.Where(r => r.CoatingPerFace is 0 or null).MinBy(r => Math.Abs(r.Thickness!.Value - block))!;
        var row = coating == 0 || bare.CoatingPerFace is null ? bare : Rows.FirstOrDefault(r => r.Thickness == bare.Thickness && r.CoatingPerFace == coating);
        return Math.Abs(bare.Thickness!.Value - block) > 1.5 || row is null ? null : "nbr6120:componente:" + row.Id;
    }

    public (double Weight, string Basis) Weight(double thickness, int coating)
    {
        if (Density is { } gamma)
            return (gamma * thickness, FormattableString.Invariant($"{gamma:0.##} kN/m³ × {thickness * 100:0.#} cm"));
        if (Rows[0].Thickness is null)
            return (Rows[0].Weight, Rows[0].Source.ToString());
        var block = Math.Max(thickness * 100 - 2 * coating, 1);
        var bare = Rows.Where(r => r.CoatingPerFace is 0 or null).MinBy(r => Math.Abs(r.Thickness!.Value - block))!;
        // sem a linha revestida na tabela (bloco de vidro): a argamassa da própria tabela, 19 kN/m³ nas duas faces
        var coat = (Rows.FirstOrDefault(r => r.Thickness == bare.Thickness && r.CoatingPerFace == coating)?.Weight ?? bare.Weight + 0.38 * coating) - bare.Weight;
        var scaled = Math.Abs(bare.Thickness!.Value - block) > 1.5;
        return (bare.Weight * (scaled ? block / bare.Thickness.Value : 1) + coat,
            FormattableString.Invariant($"{bare.Source}, bloco de {bare.Thickness:0.#} cm{(scaled ? $" na proporção de {block:0.#} cm" : "")}, {coating} cm por face"));
    }
}

/// <summary>Escolhas da proposta de carga de parede.</summary>
/// <param name="MaterialOf">Material de cada parede; nulo = a parede não vira carga.</param>
/// <param name="Coating">Revestimento por face (0, 1 ou 2 cm), incluído na espessura do IFC.</param>
/// <param name="DeductOpenings">Tira a área de portas e janelas (o peso fica uniforme na parede).</param>
public sealed record IfcWallLoadChoice(Func<IfcPlanWall, WallMaterial?> MaterialOf, int Coating = 2, bool DeductOpenings = false, string Case = IfcWallLoads.CaseName);

/// <summary>
/// Peso das paredes do IFC de arquitetura nas vigas e nas lajes que já estão no modelo: cada parede desce para a viga embaixo
/// dela (as duas larguras se sobrepõem) e, no trecho sem viga, para a laje, como carga em linha. A altura para na face de
/// baixo da viga de cima. Vai ao quadro de propostas, uma operação por nível; nada entra sem aprovar.
/// </summary>
public static class IfcWallLoads
{
    public const string CaseName = "Paredes";

    /// <summary>Nome de quem propõe, no registro da sessão.</summary>
    public const string Client = "paredes do IFC";

    /// <summary>Ponta de parede sem apoio que se perde no encontro (o eixo passa da viga meia espessura): o peso dela vai para o resto.</summary>
    private const double Stub = 0.30;

    /// <summary>Materiais da lista: alvenarias da Tabela 2, divisórias da Tabela 3 e concreto armado (NBR 6120:2019).</summary>
    public static IReadOnlyList<WallMaterial> Materials { get; } =
    [
        .. Nbr6120.Edition2019.Components.Where(c => c.Group is "Alvenaria de vedação" or "Alvenaria estrutural")
            .GroupBy(c => c.Component).OrderByDescending(g => g.First().Group, StringComparer.Ordinal)
            .Select(g => new WallMaterial(g.Key, g.Key) { Rows = [.. g] }),
        .. Nbr6120.Edition2019.Components.Where(c => c.Group == "Divisórias e caixilhos").Select(c => new WallMaterial(c.Component, c.Component) { Rows = [c] }),
        new WallMaterial("Concreto armado", "Concreto armado") { Density = 25 },
    ];

    /// <summary>Material com que a parede começa: pelo nome do tipo e, sem pista, bloco cerâmico de vedação (furo horizontal).</summary>
    public static WallMaterial Default(IfcPlanWall w)
    {
        var name = w.TypeName ?? "";
        bool Is(string pattern) => Regex.IsMatch(name, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var start = Is("vidro|glass|glaz|cortina|curtain|storefront") ? "Caixilho de piso a piso"
            : Is("drywall|dry wall|gesso|gypsum|gwb|stud|partition") ? "Drywall"
            : Is("celular|autoclav|aerated") ? "Bloco de concreto celular"
            : Is("bloco de concreto|bloco concreto|concrete block|cmu|masonry unit") ? "Bloco de concreto vazado (classe C)"
            : Is("concret") ? "Concreto armado"
            : Is("maciço|macico|brick") ? "Tijolo cerâmico maciço"
            : "Bloco cerâmico vazado (furo horizontal)";
        return Materials.First(m => m.Id.StartsWith(start, StringComparison.Ordinal));
    }

    /// <summary>Tipo da parede para escolher o material: o nome do tipo no IFC ou, sem ele, a espessura.</summary>
    public static string TypeOf(IfcPlanWall w) => w.TypeName ?? $"{w.Thickness * 100:0.#} cm";

    /// <summary>
    /// Pavimentos do IFC à mostra nas máscaras dele e onde cada ponto cai no modelo: a máscara de um pavimento só leva o piso
    /// dele para a cota dela; a do IFC inteiro só soma a cota dela.
    /// </summary>
    public static (IReadOnlyList<string> Storeys, Func<string, Vec3, Vec3> Place) Masks(IfcPlan plan, IEnumerable<ModelUnderlay> masks)
    {
        var layers = plan.Lines.Select(l => l.Layer).Distinct().ToList();
        var places = new Dictionary<string, Func<Vec3, Vec3>>();
        foreach (var m in masks.Where(m => m.Visible))
        {
            var shown = plan.Storeys.Where(s => layers.Any(l => l.StartsWith(IfcPlan.Layer(s.Name, ""), StringComparison.Ordinal)
                && m.HiddenLayers?.Contains(l, StringComparer.OrdinalIgnoreCase) != true)).ToList();
            var floor = shown.Count == 1 && m.HiddenLayers is not null ? shown[0].Elevation : 0;
            foreach (var s in shown)
            {
                places.TryAdd(s.Name, p => new Vec3(m.Origin[0] + (p.X - m.Base[0]) * m.Scale, m.Origin[1] + (p.Y - m.Base[1]) * m.Scale, m.Origin[2] + p.Z - floor));
            }
        }

        return ([.. places.Keys], (storey, p) => places.TryGetValue(storey, out var place) ? place(p) : p);
    }

    /// <summary>Operações, uma por nível, com o pavimento de cada uma, e os avisos do que ficou de fora.</summary>
    /// <param name="place">Ponto do modelo de um ponto do IFC no pavimento dado (a máscara pode ter sido movida); nulo = o próprio ponto.</param>
    public static (IReadOnlyList<WallLoadsOp> Operations, IReadOnlyList<string> Storeys, IReadOnlyList<string> Warnings) Build(ModelDocument d, IfcPlan plan,
        IfcWallLoadChoice choice, IReadOnlyCollection<string>? storeys = null, Func<string, Vec3, Vec3>? place = null)
    {
        var level = d.Members.Values.Where(LineSupports.IsHorizontal).ToList();
        var slabs = d.Plates.Values.Where(LineSupports.IsHorizontal).ToList();
        var beams = new List<(double Z, string Storey, WallOnBeam Load)>();
        var plates = new List<(double Z, string Storey, WallOnSlab Load)>();
        var unknown = 0;
        var unsupported = new List<(string Storey, double Length)>();
        var all = plan.Walls.Where(w => storeys is null || storeys.Contains(w.Storey)).ToList();
        var walls = all.Where(w => !w.IsPillar).ToList();
        foreach (var w in walls)
        {
            if (choice.MaterialOf(w) is not { } material)
                continue;
            if (!(w.Height > 0.05) || !(w.Length > 0.05))
            {
                unknown++;
                continue;
            }

            Vector3 At(double x, double y)
            {
                var p = place is null ? new Vec3(x, y, w.Base) : place(w.Storey, new(x, y, w.Base));
                return new(p.X, p.Y, p.Z);
            }

            var wall = new Line(At(w.X1, w.Y1), At(w.X2, w.Y2));
            var height = Math.Min(w.Height, Clear(level, wall, w));
            var weight = material.Weight(w.Thickness, choice.Coating).Weight * height;
            if (choice.DeductOpenings)
            {
                var holes = w.Openings.Sum(o => (o.To - o.From) * Math.Max(Math.Min(o.Top, height) - o.Bottom, 0));
                weight *= Math.Max(1 - holes / (w.Length * height), 0);
            }

            if (weight < 1e-3)
                continue;

            var spots = LineSupports.Find(level, slabs, wall.A, wall.B, w.Thickness);
            var covered = spots.Sum(s => s.To - s.From);
            var missing = wall.Length - covered;
            if (covered > 0 && missing <= Math.Max(2 * Stub, 0.05 * wall.Length) && spots.Gaps(wall.Length) <= Stub)
                weight *= wall.Length / covered; // as pontas do encontro: o peso total da parede fica
            else if (missing > 1e-3)
                unsupported.Add((w.Storey, missing));

            var q = Math.Round(weight, 2);
            var item = material.Item(w.Thickness, choice.Coating);
            foreach (var s in spots)
            {
                if (s.Member is { } m)
                    beams.Add((m.Start.Z, w.Storey, new WallOnBeam(m.Id, R(s.MemberFrom), R(s.MemberTo), q) { Item = item }));
                else if (s.Plate is { } p)
                    plates.Add((p.Outline[0].Z, w.Storey, new WallOnSlab(p.Id, R(s.Start.X), R(s.Start.Y), R(s.End.X), R(s.End.Y), q) { Item = item }));
            }
        }

        var ops = new List<WallLoadsOp>();
        var tags = new List<string>();
        var existing = d.LoadCases.FirstOrDefault(c => string.Equals(c.Name, choice.Case, StringComparison.OrdinalIgnoreCase));
        var levels = beams.Select(b => (b.Z, b.Storey)).Concat(plates.Select(p => (p.Z, p.Storey))).GroupBy(x => Math.Round(x.Z, 2))
            .Select(g => (Z: g.Key, g.GroupBy(x => x.Storey).MaxBy(s => s.Count())!.Key)).ToList();
        // Nível que perdeu todas as paredes na revisão da arquitetura: as cargas antigas saem.
        if (existing is not null)
        {
            levels.AddRange(existing.Loads.Select(l => WallLoadsOp.Level(d, l)).OfType<double>().Select(z => Math.Round(z, 2)).Distinct()
                .Where(z => !levels.Any(l => l.Z == z))
                .Select(z => (z, plan.Storeys.FirstOrDefault(s => (storeys is null || storeys.Contains(s.Name))
                    && Math.Abs((place is null ? s.Elevation : place(s.Name, new(0, 0, s.Elevation)).Z) - z) <= LineSupports.LevelGap)?.Name))
                .Where(x => x.Name is not null).Select(x => (x.z, x.Name!)));
        }

        foreach (var (z, storey) in levels.OrderBy(l => l.Z))
        {
            var op = new WallLoadsOp(choice.Case, z, [.. beams.Where(b => Math.Round(b.Z, 2) == z).Select(b => b.Load)],
                [.. plates.Where(p => Math.Round(p.Z, 2) == z).Select(p => p.Load)]);
            var before = (existing?.Loads ?? []).Where(l => WallLoadsOp.At(d, l, z)).Select(Text).Order().ToList();
            if (before.Count > 0 && before.SequenceEqual(op.Loads(d).Select(Text).Order()))
                continue; // nada mudou nesse nível
            ops.Add(op);
            tags.Add(storey);
        }

        var warnings = new List<string>();
        foreach (var g in unsupported.GroupBy(u => u.Storey))
            warnings.Add(string.Create(Pt, $"{g.Key}: {g.Sum(u => u.Length):0.0} m de parede sem viga nem laje embaixo ({g.Count()} parede(s)) ficaram sem carga."));
        if (all.Count > walls.Count)
            warnings.Add($"{all.Count - walls.Count} parede(s) tão curta(s) quanto a espessura ficaram sem carga: são pilares desenhados como parede na arquitetura.");
        if (unknown > 0)
            warnings.Add($"{unknown} parede(s) sem altura ou comprimento legível no IFC ficaram sem carga.");
        return (ops, tags, warnings);
    }

    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-BR");

    private static double R(double v) => Math.Round(v, 3);

    private static string Text(object load) => load switch
    {
        MemberUniformLoad l => FormattableString.Invariant($"b{l.Member.Id} {l.Direction} {l.Value:0.00}"),
        MemberDistributedLoad l => FormattableString.Invariant($"b{l.Member.Id} {l.Direction} {l.StartValue:0.00} {l.EndValue:0.00} {l.StartPosition:0.00} {l.EndPosition:0.00}"),
        PlateLineLoad l => FormattableString.Invariant($"l{l.Plate} {l.Value:0.00} {l.Start.X:0.00} {l.Start.Y:0.00} {l.End.X:0.00} {l.End.Y:0.00}"),
        _ => load.ToString()!,
    };

    private sealed record Line(Vector3 A, Vector3 B)
    {
        public double Length { get; } = double.Hypot(B.X - A.X, B.Y - A.Y);
    }

    /// <summary>Maior trecho seguido da parede fora dos apoios.</summary>
    private static double Gaps(this IReadOnlyList<LineSupport> spots, double length)
    {
        var (at, gap) = (0.0, 0.0);
        foreach (var s in spots.OrderBy(s => s.From))
        {
            gap = Math.Max(gap, s.From - at);
            at = Math.Max(at, s.To);
        }

        return Math.Max(gap, length - at);
    }

    /// <summary>Altura livre da base da parede até a face de baixo da viga de cima que cobre pelo menos metade dela.</summary>
    private static double Clear(IReadOnlyList<Member> level, Line wall, IfcPlanWall w)
    {
        var above = level.Where(m => m.Start.Z > wall.A.Z + 1 && m.Start.Z <= wall.A.Z + w.Height + LineSupports.LevelGap)
            .Select(m => (Member: m, Over: LineSupports.Over(m, wall.A, wall.B, w.Thickness))).Where(x => x.Over is not null).ToList();
        if (above.Sum(x => x.Over!.Value.To - x.Over.Value.From) < wall.Length / 2)
            return double.MaxValue;
        return above.Max(x => Bottom(x.Member)) - wall.A.Z;

        static double Bottom(Member m)
        {
            if (m.Section.Bounds is not { } b)
                return m.Start.Z;
            return m.Start.Z + m.Placement?.Point switch
            {
                InsertionPoint.TopLeft or InsertionPoint.TopCenter or InsertionPoint.TopRight => b.ZMin - b.ZMax,
                InsertionPoint.BottomLeft or InsertionPoint.BottomCenter or InsertionPoint.BottomRight => 0,
                _ => b.ZMin,
            };
        }
    }
}
