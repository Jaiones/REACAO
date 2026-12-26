using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Scene;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>
/// Quanto cada barra recebe de um pano por kN/m² (a repartição só depende da geometria, então vale para qualquer caso), o
/// que não chegou a barra nenhuma e as barras que estão no plano do pano, dentro dele, e não recebem nada.
/// </summary>
/// <param name="Shares">Força na barra por kN/m² do pano (kN por kN/m², ou seja, a área de influência em m²).</param>
/// <param name="Unassigned">Área (m²) cuja carga não achou barra.</param>
/// <param name="Unloaded">Barras a menos de <see cref="PanelShares.Gap"/> do plano, dentro do contorno, sem carga do pano.</param>
/// <param name="OnPlates">Pano sem barra que vai como pressão à laje do mesmo plano (AnalysisModel.PanelsOnPlates).</param>
public sealed record PanelShare(int Panel, string? Name, double Area, IReadOnlyDictionary<int, double> Shares, double Unassigned, IReadOnlyList<int> Unloaded,
    bool OnPlates = false);

/// <summary>Carga de um caso: a dos panos lançada e a que chegou às barras, e a soma das cargas do cálculo contra a das reações.</summary>
/// <param name="Panels">Σ |q|·área dos panos do caso (kN).</param>
/// <param name="ToMembers">Parte dela que chegou às barras (kN).</param>
/// <param name="Applied">Resultante das forças aplicadas no cálculo, com peso próprio (kN).</param>
/// <param name="Reactions">Resultante das reações (kN).</param>
public sealed record CaseLoadBalance(string Case, double Panels, double ToMembers, Vec3 Applied, Vec3 Reactions)
{
    /// <summary>Carga dos panos que não chegou às barras, acima de 0,1 %.</summary>
    public bool PanelsLost => Panels > 0 && Panels - ToMembers > 1e-3 * Panels;

    /// <summary>Forças aplicadas e reações não se equilibram (acima de 0,1 % da maior).</summary>
    public bool Unbalanced => (Applied + Reactions).Length > 1e-3 * Math.Max(1e-6, Math.Max(Applied.Length, Reactions.Length));
}

public static class PanelShares
{
    /// <summary>
    /// Distância ao plano até a qual uma barra é tida como do pano (m). A repartição aceita 1 mm (nós gravados com 0,1 mm);
    /// entre 1 mm e 1 cm a barra está no telhado para quem olha e fica sem carga (terças do galpão inclinado, #955).
    /// </summary>
    public const double Gap = 0.01;

    public static IReadOnlyList<PanelShare> Of(StructuralModel model)
    {
        var used = model.LoadCases.SelectMany(c => c.PanelLoads).Select(l => l.Panel).ToHashSet();
        return model.LoadPanels.Where(p => used.Contains(p.Id) && p.Validate().Count == 0).OrderBy(p => p.Id)
            .AsParallel().AsOrdered().Select(p => Of(model, p)).ToList();
    }

    private static PanelShare Of(StructuralModel model, LoadPanel panel)
    {
        var area = PlaneGeometry.Area(panel.Outline);
        var result = PanelLoadDistribution.Distribute(model, panel, new PanelLoad(panel.Id, 1, LoadDirection.GlobalZ));
        var shares = result.Loads.GroupBy(l => l.Member.Id)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.StartValue * ((l.EndPosition ?? l.Member.Length) - l.StartPosition)));
        // Sem barra nenhuma, o cálculo passa o pano às lajes do mesmo plano: não é carga perdida (panos 90 e 91 do prédio de
        // 8 pavimentos). A parte do pano fora da laje, se houver, o cálculo avisa como carga fora da análise.
        if (shares.Count == 0 && OverPlate(model, panel))
            return new PanelShare(panel.Id, panel.Name, area, shares, 0, [], OnPlates: true);
        return new PanelShare(panel.Id, panel.Name, area, shares, Math.Abs(result.Unassigned), Unloaded(model, panel, shares));
    }

    /// <summary>Alguma laje no plano do pano (até 1 mm, como o cálculo) cobre o centro dele.</summary>
    private static bool OverPlate(StructuralModel model, LoadPanel panel)
    {
        var outline = panel.Outline;
        var normal = PlaneGeometry.Normal(outline);
        var origin = outline[0];
        var u = (outline[1] - origin - normal * Vector3.Dot(outline[1] - origin, normal)).Normalized();
        var v = Vector3.Cross(normal, u);
        (double X, double Y) To2D(Vector3 p) => (Vector3.Dot(p - origin, u), Vector3.Dot(p - origin, v));
        var center = outline.Aggregate((a, b) => a + b) * (1.0 / outline.Count);
        return model.Plates.Any(p => Math.Abs(Vector3.Dot(PlaneGeometry.Normal(p.Outline), normal)) > 1 - 1e-6
            && p.Outline.All(q => Math.Abs(Vector3.Dot(q - origin, normal)) <= 1e-3)
            && Inside(p.Outline.Select(To2D).ToArray(), To2D(center)));
    }

    /// <summary>Barras que o pano deveria carregar (no plano até <see cref="Gap"/>, dentro do contorno) e não carrega.</summary>
    private static List<int> Unloaded(StructuralModel model, LoadPanel panel, IReadOnlyDictionary<int, double> shares)
    {
        var outline = panel.Outline;
        var normal = PlaneGeometry.Normal(outline);
        var origin = outline[0];
        var u = (outline[1] - origin - normal * Vector3.Dot(outline[1] - origin, normal)).Normalized();
        var v = Vector3.Cross(normal, u);
        var polygon = outline.Select(p => (X: Vector3.Dot(p - origin, u), Y: Vector3.Dot(p - origin, v))).ToArray();
        var wanted = panel.Members?.ToHashSet();
        // Pano numa direção: a barra paralela à direção do vão (a viga do pórtico sob as terças) não pega a faixa de
        // ninguém, e é assim mesmo; não é barra esquecida.
        var span = panel.Distribution == PanelDistribution.OneWay && panel.SpanDirection is { } d && d.Length > 0
            ? (d - normal * Vector3.Dot(d, normal)).Normalized() : (Vector3?)null;
        var list = new List<int>();
        foreach (var m in model.Members.OrderBy(m => m.Id))
        {
            // As mesmas barras que a repartição aceita: sem lista, nem treliça nem barra de um só sentido.
            if (wanted is not null ? !wanted.Contains(m.Id) : m.Behavior == MemberBehavior.Truss || m.AxialLimit != AxialLimit.None)
                continue;
            if (shares.TryGetValue(m.Id, out var s) && Math.Abs(s) > 1e-9)
                continue;
            var a = new Vector3(m.Start.X, m.Start.Y, m.Start.Z);
            var b = new Vector3(m.End.X, m.End.Y, m.End.Z);
            if (Math.Abs(Vector3.Dot(a - origin, normal)) > Gap || Math.Abs(Vector3.Dot(b - origin, normal)) > Gap)
                continue;
            if (span is { } sd && (b - a).Length > 0 && Math.Abs(Vector3.Dot((b - a).Normalized(), sd)) > 1 - 1e-3)
                continue;
            var mid = (a + b) * 0.5;
            var p = (X: Vector3.Dot(mid - origin, u), Y: Vector3.Dot(mid - origin, v));
            // Dentro do contorno, sem as que só correm na borda (a viga de borda de outro pano no mesmo plano).
            if (Inside(polygon, p) && EdgeDistance(polygon, p) > Gap)
                list.Add(m.Id);
        }

        return list;
    }

    /// <summary>Por caso calculado: a carga dos panos lançada e a que chegou às barras, e o equilíbrio do cálculo.</summary>
    public static IReadOnlyList<CaseLoadBalance> Cases(StructuralModel document, ResultSet set, IReadOnlyList<PanelShare> shares)
    {
        var byPanel = shares.ToDictionary(s => s.Panel);
        var list = new List<CaseLoadBalance>();
        foreach (var state in set.States.Where(s => s.Kind == ResultKind.Case && s.State is AnalysisResult))
        {
            var r = (AnalysisResult)state.State!;
            double panels = 0, arrived = 0;
            foreach (var l in document.LoadCases.FirstOrDefault(c => c.Name == state.Name)?.PanelLoads ?? [])
            {
                if (document.FindLoadPanel(l.Panel) is not { } panel)
                    continue;
                var area = PlaneGeometry.Area(panel.Outline);
                panels += Math.Abs(l.Value) * area;
                if (byPanel.TryGetValue(l.Panel, out var s))
                    arrived += Math.Abs(l.Value) * (area - s.Unassigned);
            }

            var e = r.Equilibrium;
            list.Add(new CaseLoadBalance(state.Name, panels, arrived, new Vec3(e.AppliedLoads.Fx, e.AppliedLoads.Fy, e.AppliedLoads.Fz),
                new Vec3(e.Reactions.Fx, e.Reactions.Fy, e.Reactions.Fz)));
        }

        return list;
    }

    private static bool Inside((double X, double Y)[] polygon, (double X, double Y) p)
    {
        var inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            var (a, b) = (polygon[i], polygon[j]);
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }

        return inside;
    }

    private static double EdgeDistance((double X, double Y)[] polygon, (double X, double Y) p)
    {
        var best = double.MaxValue;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            var (a, b) = (polygon[j], polygon[i]);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / Math.Max(1e-18, dx * dx + dy * dy), 0, 1);
            best = Math.Min(best, Math.Sqrt(Math.Pow(p.X - a.X - t * dx, 2) + Math.Pow(p.Y - a.Y - t * dy, 2)));
        }

        return best;
    }
}
