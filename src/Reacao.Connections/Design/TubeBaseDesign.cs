using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Placa de base de pilar tubular (m): placa <paramref name="Length"/> × <paramref name="Width"/> × <paramref name="Plate"/>
/// centrada no tubo, quatro chumbadores a <paramref name="Edge"/> das bordas, filete em volta do tubo e concreto de
/// f_ck <paramref name="Fck"/> (kN/m²). <paramref name="Length"/> vai na direção h do tubo (z local).
/// </summary>
public sealed record TubeBaseLayout(double Length, double Width, double Plate, double Anchor, double Edge, double WeldLeg, double Fck);

/// <summary>Esforços da base: maior compressão, maior tração (positivas) e maior cortante resultante (kN).</summary>
public sealed record BaseForces(string Combination, double Compression, double Tension, double Shear);

/// <summary>
/// Base articulada de pilar tubular (CHS ou RHS) pelo método da área efetiva do SCI P358 (2014) cap. 7, verificações 1 a
/// 4 (exemplos 3 e 4 do item 7), com as resistências da NBR 8800:2024: concreto pela pressão de contato (6.6.5, sem
/// contar o bloco: A₂ = A₁), espessura mínima com γ_a1, filete (6.2.5) e chumbadores à tração e ao corte (6.3.3). A
/// tração (arrancamento) vai toda para os chumbadores; a flexão da placa na tração e a ancoragem no concreto ficam de fora.
/// </summary>
public static class TubeBaseDesign
{
    private const string Prefix = "ligacao.base-tubo";
    private const string AnchorSteel = "ASTM A36";

    /// <summary>
    /// Aba c da área efetiva em volta da parede (P358 7, verificação 2): sem sobreposição, CHS A = π·(d − t)·(t + 2c) e RHS
    /// A = P·(t + 2c), P = 2·(h + b − 2t); se c passar da metade do vão interno, a área fica cheia: CHS π·(d/2 + c)², RHS
    /// (h + 2c)·(b + 2c).
    /// </summary>
    public static double Outstand(BraceSection s, double area)
    {
        ArgumentNullException.ThrowIfNull(s);
        var t = s.Thickness;
        if (s.Shape == BraceShape.CircularTube)
        {
            var c = (area / (Math.PI * (s.Width - t)) - t) / 2;
            return c <= (s.Width - 2 * t) / 2 ? c : Math.Sqrt(area / Math.PI) - s.Width / 2;
        }

        var (h, b) = (s.Width, s.Depth);
        var open = (area / (2 * (h + b - 2 * t)) - t) / 2;
        if (open <= (Math.Min(h, b) - 2 * t) / 2)
        {
            return open;
        }

        // 4c² + 2(h + b)c + hb − A = 0
        var p = h + b;
        return (-2 * p + Math.Sqrt(4 * p * p - 16 * (h * b - area))) / 8;
    }

    /// <summary>Espessura mínima da placa (P358 7, verificação 3): c·√(3·f_jd·γ/f_y).</summary>
    public static double MinThickness(double c, double fjd, double fy, double gamma) => c * Math.Sqrt(3 * fjd * gamma / fy);

    /// <summary>Verifica a base para os esforços dados.</summary>
    public static CalcStep Check(BraceSection s, TubeBaseLayout l, double compression, double tension, double shear, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        if (!s.Tube)
        {
            throw new ArgumentException("A base de tubo é só para CHS ou RHS.");
        }

        var plate = ConnectionMaterials.Steel(BracingDesign.Steel);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: placa de base de tubo" };
        var books = new[] { new BookReference("sci-p358", "item 7, exemplos 3 e 4") };

        // 1. Área necessária pela pressão de contato do concreto.
        var a1 = l.Length * l.Width;
        var bearing = Nbr8800Connections.ConcreteBearing(l.Fck, a1, a1);
        root.Add(bearing.Trail);
        var fjd = bearing.Resistance;
        var required = Math.Max(compression, 1e-6) / fjd;
        var c = Outstand(s, required);
        var (h, b) = s.Shape == BraceShape.CircularTube ? (s.Width, s.Width) : (s.Width, s.Depth);
        var fits = Math.Max((h + 2 * c) / l.Length, (b + 2 * c) / l.Width);
        root.Add(new CalcStep
        {
            Id = Prefix + ".area-efetiva",
            Title = "Área efetiva em volta do tubo",
            Formula = s.Shape == BraceShape.CircularTube ? "A_ef = π·(d − t)·(t + 2c) = N_Sd/σ_c,Rd" : "A_ef = 2·(h + b − 2t)·(t + 2c) = N_Sd/σ_c,Rd",
            Symbols = new[] { new TrailSymbol("A_ef", required, "m²", "área necessária"), new TrailSymbol("c", c, "m", "aba em volta da parede") },
            Value = c,
            Unit = "m",
            Books = books,
            Comment = "A área efetiva precisa caber na placa.",
            Verdict = new TrailVerdict(fits <= 1, fits),
        });

        // 3. Espessura da placa.
        var tmin = MinThickness(c, fjd, plate.Fy, Nbr8800.GammaA1);
        root.Add(new CalcStep
        {
            Id = Prefix + ".espessura",
            Title = "Espessura da placa",
            Formula = "t_p ≥ c·√(3·σ_c,Rd·γ_a1/f_y)",
            Symbols = new[] { new TrailSymbol("t_p", l.Plate, "m", "placa"), new TrailSymbol("f_y", plate.Fy, "kN/m²", BracingDesign.Steel) },
            Value = tmin,
            Unit = "m",
            Books = books,
            Verdict = new TrailVerdict(l.Plate >= tmin - 1e-9, tmin / l.Plate),
        });

        // 4. Solda: a cortante num quarto do contorno de cada lado (CHS) ou nos dois lados b (RHS), como no P358.
        var weld = s.Shape == BraceShape.CircularTube ? 2 * Math.PI * s.Width / 4 : 2 * (b - 2 * l.WeldLeg);
        root.Add(Nbr8800Connections.FilletWeld(l.WeldLeg, weld, BracingDesign.Fw, force: shear).Trail.Titled("Solda do tubo na placa, à cortante"));

        // Chumbadores: tração dividida pelos quatro; cortante também.
        var rod = BoltMaterial.Rod(ConnectionMaterials.Steel(AnchorSteel));
        root.Add(Nbr8800Connections.BoltTension(l.Anchor, rod, anchorRod: true, force: tension / 4).Trail.Titled("Chumbador à tração"));
        root.Add(Nbr8800Connections.BoltShear(l.Anchor, rod, force: shear / 4).Trail.Titled("Chumbador ao corte"));
        return Parts.Close(root);
    }

    /// <summary>
    /// Escada: placa com 100 a 250 mm além do tubo de cada lado, espessura de 12,5 a 50 mm e chumbadores de 16 a 32 mm,
    /// nessa ordem de prioridade (primeiro a espessura, depois o chumbador, por último o tamanho da placa).
    /// </summary>
    public static IEnumerable<TubeBaseLayout> Ladder(BraceSection s, double fck = 25e3)
    {
        ArgumentNullException.ThrowIfNull(s);
        var (h, b) = s.Shape == BraceShape.CircularTube ? (s.Width, s.Width) : (s.Width, s.Depth);
        foreach (var margin in new[] { 0.10, 0.15, 0.20, 0.25 })
        {
            double Round(double x) => Math.Ceiling(x / 0.05 - 1e-9) * 0.05;
            foreach (var d in new[] { 0.016, 0.019, 0.022, 0.025, 0.032 })
            {
                foreach (var t in new[] { 0.0125, 0.016, 0.019, 0.0224, 0.025, 0.0315, 0.0375, 0.0445, 0.050 })
                {
                    yield return new TubeBaseLayout(Round(h + 2 * margin), Round(b + 2 * margin), t, d, Math.Max(0.05, 2 * d), 0.006, fck);
                }
            }
        }
    }

    /// <summary>O primeiro degrau que passa; se nenhum passar, o de menor aproveitamento.</summary>
    public static TubeBaseLayout Size(BraceSection s, BaseForces f)
    {
        ArgumentNullException.ThrowIfNull(f);
        TubeBaseLayout? best = null;
        var lowest = double.MaxValue;
        foreach (var l in Ladder(s))
        {
            var v = Check(s, l, f.Compression, f.Tension, f.Shear).Verdict!;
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

    /// <summary>Maior compressão, tração e cortante resultante na ponta do pilar no nó, nas combinações últimas.</summary>
    public static BaseForces Governing(IDesignForces forces, Member column, int node)
    {
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(column);
        var (name, max) = ("", -1.0);
        double compression = 0, tension = 0, shear = 0;
        foreach (var c in forces.Combinations.Where(c => c.Ultimate))
        {
            var s = forces.Stations(column.Id, c.Name);
            if (s.Count == 0)
            {
                continue;
            }

            var f = column.Start.Id == node ? s[0] : s[^1];
            var v = Math.Sqrt(f.Vy * f.Vy + f.Vz * f.Vz);
            (compression, tension, shear) = (Math.Max(compression, -f.N), Math.Max(tension, f.N), Math.Max(shear, v));
            if (Math.Abs(f.N) + v > max)
            {
                (name, max) = (c.Name, Math.Abs(f.N) + v);
            }
        }

        return new BaseForces(name, compression, tension, shear);
    }
}
