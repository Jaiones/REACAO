using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Wind;

/// <summary>Um caso de vento gerado, com a direção (graus a partir de +X, anti-horário visto de +Z) e o Cpi usado.</summary>
public sealed record WindCase(LoadCase Case, double Direction, double Cpi);

/// <summary>Resultado da geração: casos, pressão dinâmica usada (kN/m²) e avisos para o memorial.</summary>
public sealed record WindGeneration(IReadOnlyList<WindCase> Cases, double DynamicPressure, IReadOnlyList<string> Warnings);

/// <summary>
/// Gera os casos de vento da NBR 6123 sobre os panos de carga (5.1c do roteiro, ADR 0120) para uma edificação de planta
/// retangular alinhada aos eixos X e Y, com paredes verticais e telhado plano ou de duas águas com cumeeira paralela ao
/// lado maior. Cada pano recebe uma pressão uniforme q·(Ce − Cpi) na normal (<see cref="LoadDirection.LocalZ"/>), pela
/// zona onde fica o seu centro. O modelo não é alterado: quem chama decide se acrescenta os casos.
/// </summary>
public static class WindCaseGenerator
{
    private const double Tolerance = 1e-6;

    /// <summary>Gera os casos com os dados de vento gravados no modelo (<see cref="StructuralModel.Wind"/>, formato 15).</summary>
    public static WindGeneration Generate(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var w = model.Wind ?? throw new InvalidOperationException("O modelo não tem dados de vento.");
        var errors = w.Validate();
        if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
        var code = w.Edition switch
        {
            "NBR6123:2023" => Nbr6123.Edition2023,
            "NBR6123:1988" => Nbr6123.Edition1988,
            _ => throw new InvalidOperationException($"Edição \"{w.Edition}\" da NBR 6123 não cadastrada."),
        };
        return Generate(
            model, code, w.V0, w.S1, Enum.Parse<TerrainCategory>(w.Category),
            w.BuildingClass is null ? null : Enum.Parse<BuildingClass>(w.BuildingClass), w.S3Group, w.Cpi, w.Directions, w.Panels);
    }

    public static WindGeneration Generate(
        StructuralModel model, Nbr6123 code, double v0, double s1, TerrainCategory category, BuildingClass? buildingClass,
        int s3Group, IReadOnlyList<double> cpi, IReadOnlyList<double>? directions = null, IReadOnlyList<int>? panels = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(code);
        if (cpi is null || cpi.Count == 0) throw new ArgumentException("Informe ao menos um Cpi.", nameof(cpi));
        directions ??= [0, 90, 180, 270];
        if (directions.Any(d => Math.Abs(Math.IEEERemainder(d, 90)) > Tolerance))
            throw new ArgumentException("Só direções múltiplas de 90°: a planta retangular segue as Tabelas 6 e 7.", nameof(directions));

        var selected = model.LoadPanels.Where(p => panels is null || panels.Contains(p.Id)).OrderBy(p => p.Id).ToList();
        if (selected.Count == 0) throw new ArgumentException("Nenhum pano de carga para receber o vento.", nameof(panels));

        var warnings = new List<string>();
        if (code.Status != DataStatus.Reviewed) warnings.Add($"DADOS_A_CONFERIR: os dados da {code.Designation}:{code.Edition} ainda não foram conferidos.");

        var points = selected.SelectMany(p => p.Outline).ToList();
        var (x0, x1, y0, y1) = (points.Min(p => p.X), points.Max(p => p.X), points.Min(p => p.Y), points.Max(p => p.Y));
        var (z0, zTop) = (points.Min(p => p.Z), points.Max(p => p.Z));
        var center = new Vector3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + zTop) / 2);
        var (lx, ly, height) = (x1 - x0, y1 - y0, zTop - z0);
        if (lx <= Tolerance || ly <= Tolerance || height <= Tolerance) throw new ArgumentException("Os panos não formam um volume.", nameof(panels));
        var longAlongX = lx >= ly;
        var (a, b) = longAlongX ? (lx, ly) : (ly, lx);

        var info = selected.Select(p => (Panel: p, Normal: PlaneGeometry.Normal(p.Outline), Center: Centroid(p.Outline))).ToList();
        var walls = info.Where(i => Math.Abs(i.Normal.Z) < 0.05).ToList();
        var roofs = info.Except(walls).ToList();
        var eave = walls.Count > 0 ? walls.Max(w => w.Panel.Outline.Max(p => p.Z)) - z0 : height;

        // shortcut: um só q, com S2 no topo (a favor da segurança); dividir em faixas de altura quando houver edifícios altos.
        var cls = buildingClass ?? code.ClassFor(Math.Max(a, height));
        var s2 = code.S2(category, cls, height).Value;
        var q = code.DynamicPressure(code.CharacteristicSpeed(v0, s1, s2, code.S3(s3Group).Value));
        warnings.Add($"q = {q:0.###} kN/m² com S2 a {height:0.##} m (topo), categoria {category}, classe {cls}; zonas pelo centro de cada pano.");

        var wallCe = code.Coefficients.Walls(eave, b, a);
        var theta = roofs.Count == 0 ? 0 : roofs.Max(r => Math.Acos(Math.Min(1, Math.Abs(r.Normal.Z))) * 180 / Math.PI);
        RoofCoefficients? roofCe = null;
        var ridgeOk = roofs.All(r => Math.Abs(Horizontal(Up(r.Normal), longAlongX).Along) < 0.05);
        if (roofs.Count > 0 && !ridgeOk)
            warnings.Add("Telhado sem vento: a cumeeira não é paralela ao lado maior (caso fora da Tabela 7).");
        else if (roofs.Count > 0)
            roofCe = code.Coefficients.TwoSlopeRoof(eave, b, a, Math.Round(theta, 6));

        var cases = new List<WindCase>();
        foreach (var direction in directions)
        {
            var rad = direction * Math.PI / 180;
            var w = new Vector3(Math.Round(Math.Cos(rad)), Math.Round(Math.Sin(rad)), 0);
            var alpha0 = longAlongX ? Math.Abs(w.X) > 0.5 : Math.Abs(w.Y) > 0.5;
            var extent = alpha0 ? a : b;
            var start = Vector3.Dot(center, w) - extent / 2;
            var x = Math.Min(Math.Max(b / 3, a / 4), 2 * eave);
            foreach (var c in cpi)
            {
                var load = new LoadCase($"Vento {direction:0}° Cpi {c:+0.0#;-0.0#;0}") { Nature = LoadNature.Wind, WindOrigin = new WindCaseOrigin(direction, c) };
                load.Description = $"{code.Designation}:{code.Edition}, gerado pelo Reação: vento a {direction:0}°, Cpi = {c:0.0#}, q = {q:0.###} kN/m².";
                foreach (var (panel, normal, centroid) in info)
                {
                    var s = Vector3.Dot(centroid, w) - start;
                    double? ce;
                    Vector3 outward;
                    if (walls.Any(i => i.Panel == panel))
                    {
                        outward = Vector3.Dot(normal, centroid - center) >= 0 ? normal : normal * -1;
                        var facing = Vector3.Dot(outward, w);
                        ce = alpha0
                            ? facing < -0.5 ? wallCe.C0 : facing > 0.5 ? wallCe.D0 : s <= x ? wallCe.A1B1 : s <= a / 2 ? wallCe.A2B2 : wallCe.A3B3 ?? wallCe.A2B2
                            : facing < -0.5 ? wallCe.A90 : facing > 0.5 ? wallCe.B90 : s <= Math.Min(2 * eave, b / 2) ? wallCe.C1D1 : wallCe.C2D2;
                    }
                    else
                    {
                        outward = Up(normal);
                        if (roofCe is null) continue;
                        var windward = theta < 0.5 ? s <= b / 2 : Vector3.Dot(outward, w) < 0;
                        ce = alpha0
                            ? roofCe.Ce[s <= x ? "0:EG" : s <= a / 2 ? "0:FH" : "0:IJ"]
                            : roofCe.Ce[windward ? "90:EFI" : "90:GHJ"];
                    }

                    // Ce − Cpi positivo empurra para dentro (contra a normal externa).
                    var inward = q * (ce.Value - c);
                    load.Add(new PanelLoad(panel.Id, -inward * Math.Sign(Vector3.Dot(normal, outward)), LoadDirection.LocalZ));
                }

                cases.Add(new WindCase(load, direction, c));
            }
        }

        return new WindGeneration(cases, q, warnings);
    }

    private static Vector3 Centroid(IReadOnlyList<Vector3> outline) =>
        outline.Aggregate(Vector3.Zero, (sum, p) => sum + p) * (1.0 / outline.Count);

    private static Vector3 Up(Vector3 n) => n.Z >= 0 ? n : n * -1;

    // Componente horizontal da normal ao longo do lado maior (zero quando a cumeeira é paralela a ele).
    private static (double Along, double Across) Horizontal(Vector3 n, bool longAlongX) => longAlongX ? (n.X, n.Y) : (n.Y, n.X);
}
