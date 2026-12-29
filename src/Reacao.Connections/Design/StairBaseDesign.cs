using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Pé do banzo de escada (m): placa horizontal <paramref name="Length"/> (na direção do banzo em planta) ×
/// <paramref name="Width"/> × <paramref name="Plate"/> sob o banzo, quatro chumbadores a <paramref name="Edge"/> das bordas,
/// filete em volta do perfil e concreto de f_ck <paramref name="Fck"/> (kN/m²).
/// </summary>
public sealed record StairBaseLayout(double Length, double Width, double Plate, double Anchor, double Edge, double WeldLeg, double Fck);

/// <summary>
/// Pé articulado do banzo de escada (I ou U em pé, inclinado de 25° a 60°) apoiado no concreto, pela NBR 8800:2024: o
/// banzo é cortado na horizontal e soldado na placa. A força do banzo é decomposta em vertical e horizontal pelos
/// módulos (a favor da segurança): R_v = |N|·sen α + V·cos α e H = |N|·cos α + V·sen α. Concreto pela pressão de contato
/// (6.6.5, sem o bloco: A₂ = A₁), placa em balanço além da projeção do perfil (como na verificação 3 do SCI P358 cap. 7,
/// com a pressão atuante), filete (6.2.5) com a resultante e chumbadores à tração (arrancamento N_t·sen α) e ao corte
/// (H, 6.3.3).
/// </summary>
public static class StairBaseDesign
{
    private const string Prefix = "ligacao.pe-escada";
    private const string AnchorSteel = "ASTM A36";

    /// <summary>Projeção do perfil de altura <paramref name="depth"/> cortado na horizontal: d/sen α ao longo do banzo.</summary>
    public static double Footprint(double depth, double slope) => depth / Math.Sin(slope);

    /// <summary>Verifica o pé para compressão e tração no eixo do banzo e cortante resultante (kN, positivos).</summary>
    /// <param name="depth">Altura d do perfil.</param>
    /// <param name="width">Largura da mesa b_f.</param>
    /// <param name="slope">Inclinação α do banzo (rad).</param>
    public static CalcStep Check(double depth, double width, double slope, StairBaseLayout l, double compression, double tension, double shear, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(l);
        if (!(depth > 0) || !(width > 0) || !(slope > 0) || !(slope < Math.PI / 2) || !(compression >= 0) || !(tension >= 0) || !(shear >= 0))
        {
            throw new ArgumentException("Perfil com altura e mesa, banzo inclinado e esforços positivos.");
        }

        var (sin, cos) = (Math.Sin(slope), Math.Cos(slope));
        var axial = Math.Max(compression, tension);
        var (vertical, horizontal) = (compression * sin + shear * cos, axial * cos + shear * sin);
        var plate = ConnectionMaterials.Steel(BracingDesign.Steel);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: pé do banzo de escada" };

        // Concreto: a reação vertical na placa toda.
        var area = l.Length * l.Width;
        var bearing = Nbr8800Connections.ConcreteBearing(l.Fck, area, area);
        root.Add(bearing.Trail);
        var pressure = vertical / area;
        root.Add(new CalcStep
        {
            Id = Prefix + ".concreto",
            Title = "Pressão no concreto sob a placa",
            Formula = "σ_c = R_v/(L·B) ≤ σ_c,Rd",
            Symbols = new[] { new TrailSymbol("R_v", vertical, "kN", "|N|·sen α + V·cos α"), new TrailSymbol("L·B", area, "m²", "placa") },
            Value = pressure,
            Unit = "kN/m²",
            Norm = Nbr8800.Ref("6.6.5"),
            Verdict = new TrailVerdict(pressure <= bearing.Resistance, pressure / bearing.Resistance),
        });

        // Placa: balanço c além da projeção do perfil, sob a pressão atuante.
        var c = Math.Max((l.Length - Footprint(depth, slope)) / 2, (l.Width - width) / 2);
        var tmin = TubeBaseDesign.MinThickness(c, pressure, plate.Fy, Nbr8800.GammaA1);
        root.Add(new CalcStep
        {
            Id = Prefix + ".espessura",
            Title = "Espessura da placa",
            Formula = "t_p ≥ c·√(3·σ_c·γ_a1/f_y), σ_c = R_v/(L·B)",
            Symbols = new[]
            {
                new TrailSymbol("R_v", vertical, "kN", "|N|·sen α + V·cos α"), new TrailSymbol("c", c, "m", "balanço além do perfil"),
                new TrailSymbol("t_p", l.Plate, "m", "placa"), new TrailSymbol("f_y", plate.Fy, "kN/m²", BracingDesign.Steel),
            },
            Value = tmin,
            Unit = "m",
            Books = new[] { new BookReference("sci-p358", "item 7, verificação 3") },
            Verdict = new TrailVerdict(l.Plate >= tmin - 1e-9, tmin / l.Plate),
        });

        // Solda em volta do perfil: a resultante do banzo no contorno 2·(d + b_f) (menor que o contorno real).
        var resultant = Math.Sqrt(axial * axial + shear * shear);
        root.Add(Nbr8800Connections.FilletWeld(l.WeldLeg, 2 * (depth + width), BracingDesign.Fw, force: resultant).Trail.Titled("Solda do banzo na placa"));

        var rod = BoltMaterial.Rod(ConnectionMaterials.Steel(AnchorSteel));
        var pulled = Nbr8800Connections.BoltTension(l.Anchor, rod, anchorRod: true, force: tension * sin / 4);
        var sheared = Nbr8800Connections.BoltShear(l.Anchor, rod, force: horizontal / 4);
        root.Add(pulled.Trail.Titled("Chumbador à tração"));
        if (tension * sin / 4 > 1e-6)
            root.Add(ConnectionChecks.ConePending(tension * sin / 4, l.Length - 2 * l.Edge, l.Width - 2 * l.Edge, l.Anchor));
        root.Add(ConnectionChecks.AnchorShear(sheared.Trail, horizontal / 4, l.Length - 2 * l.Edge, l.Width - 2 * l.Edge, l.Anchor));
        // Tração e corte no mesmo chumbador (6.3.3.4), como na base de tubo e na de cantoneira; faltava aqui (26/12).
        if (tension * sin > 0 && horizontal > 0)
        {
            root.Add(Nbr8800Connections.BoltInteraction(tension * sin / 4, pulled.Resistance, horizontal / 4, sheared.Resistance).Titled("Chumbador à tração e ao corte"));
        }

        return Parts.Close(root);
    }

    /// <summary>
    /// Degraus: placa com 100 a 200 mm além da projeção do perfil, espessura de 12,5 a 25 mm, chumbadores de 16 a 25 mm,
    /// filete de 6 mm.
    /// </summary>
    public static IEnumerable<StairBaseLayout> Ladder(double depth, double width, double slope, double fck = 25e3)
    {
        double Round(double x) => Math.Ceiling(x / 0.05 - 1e-9) * 0.05;
        foreach (var margin in new[] { 0.10, 0.15, 0.20 })
        {
            foreach (var d in new[] { 0.016, 0.019, 0.022, 0.025 })
            {
                foreach (var t in new[] { 0.0125, 0.016, 0.019, 0.025 })
                {
                    yield return new StairBaseLayout(Round(Footprint(depth, slope) + 2 * margin), Round(width + 2 * margin), t, d, Math.Max(0.05, 2 * d), 0.006, fck);
                }
            }
        }
    }

    /// <summary>O primeiro degrau que passa; senão, o de menor aproveitamento.</summary>
    public static StairBaseLayout Size(double depth, double width, double slope, BaseForces f)
    {
        ArgumentNullException.ThrowIfNull(f);
        StairBaseLayout? best = null;
        var lowest = double.MaxValue;
        foreach (var l in Ladder(depth, width, slope))
        {
            var v = Check(depth, width, slope, l, f.Compression, f.Tension, f.Shear).Verdict!;
            if (v.Ok)
            {
                return l;
            }

            if (v.Utilization < lowest)
            {
                (best, lowest) = (l, v.Utilization);
            }
        }

        return best!;
    }
}
