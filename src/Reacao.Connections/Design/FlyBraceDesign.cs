using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Aisc;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;

namespace Reacao.Connections.Design;

/// <summary>Cantoneira e parafuso da mão-francesa: perfil de catálogo e diâmetro (m).</summary>
public sealed record FlyBraceLayout(string Angle, double Bolt)
{
    /// <summary>Espessura da chapa soldada na mesa inferior da tesoura (m).</summary>
    public const double Fin = 0.008;

    /// <summary>Distâncias do furo à ponta e à borda, 1,5·d arredondado a 5 mm acima.</summary>
    public double Edge => Math.Ceiling(1.5 * Bolt / 0.005 - 1e-9) * 0.005;
}

/// <summary>
/// Mão-francesa: cantoneira a 45° da alma da terça à mesa inferior da tesoura (viga I), aparafusada numa ponta na alma
/// da terça e na outra numa chapa soldada na mesa inferior. Trava de lado a mesa inferior no nó, que comprime onde o
/// momento é negativo (perto do joelho e na sucção do vento). Contenção nodal pela AISC 360-22, Apêndice 6, 6.3.2a
/// (a NBR 8800:2024 não traz a força e a rigidez do travamento): P_br = 0,02·M_r·C_d/h_o e β_br = 10·M_r·C_d/(φ·L_br·h_o),
/// φ = 0,75, C_d = 1. A cantoneira leva P_br ao longo dela (P_br·L/a, a = projeção horizontal) e é verificada como
/// cantoneira comprimida ligada por uma aba (NBR 8800, 5.3.5.4.2); os parafusos ao corte (6.3.3.2) e à pressão de
/// contato na cantoneira e na alma da terça (6.3.3.3).
/// </summary>
public static class FlyBraceDesign
{
    private const string Prefix = "ligacao.maofrancesa";

    /// <summary>Cantoneiras tentadas, da menor para a maior.</summary>
    public static readonly IReadOnlyList<string> Angles = ["L 38,10 x 4,76", "L 50,80 x 4,76", "L 63,50 x 6,35", "L 76,20 x 6,35"];

    /// <summary>
    /// Verifica a mão-francesa de comprimento <paramref name="length"/> e projeção horizontal <paramref name="reach"/> (m),
    /// que trava a mesa inferior da tesoura de altura entre mesas <paramref name="h0"/> sob o maior momento negativo
    /// <paramref name="moment"/> (kN·m), com trecho destravado <paramref name="lbr"/> ao lado (m); alma da terça de
    /// espessura <paramref name="purlinWeb"/> e aço <paramref name="purlinSteel"/>.
    /// </summary>
    /// <param name="purlinDepth">Altura da terça: o parafuso fica a meia altura da alma, e a distância até a mesa de baixo, na
    /// direção da força, é o l_f do rasgamento na alma da terça; nula = a mesma borda da cantoneira.</param>
    public static CalcStep Check(FlyBraceLayout l, double length, double reach, double h0, double moment, double lbr, double purlinWeb, ConnectionSteel purlinSteel, int id = 0,
        double? purlinDepth = null)
    {
        ArgumentNullException.ThrowIfNull(l);
        if (!(length > 0) || !(reach > 0) || !(h0 > 0) || !(lbr > 0) || !(purlinWeb > 0))
        {
            throw new ArgumentException("A mão-francesa precisa de comprimento, projeção, altura da tesoura, trecho destravado e alma da terça.");
        }

        var profile = Profile(l.Angle);
        var q = profile.Properties;
        var a = (Reacao.Catalogs.Sections.AngleSection)profile.Section;
        var steel = ConnectionMaterials.Steel(BracingDesign.Steel);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: mão-francesa {l.Angle}" };
        var mr = Math.Abs(moment);
        var pbr = 0.02 * mr / h0;
        var force = pbr * length / reach;
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.forca",
            Title = "Força do travamento nodal",
            Formula = "P_br = 0,02·M_r·C_d/h_o; N = P_br·L/a",
            Symbols = [new("M_r", mr, "kN·m", "maior momento negativo da tesoura no nó"), new("h_o", h0, "m", "distância entre os centros das mesas"),
                new("P_br", pbr, "kN", "força do travamento"), new("L/a", length / reach, "", "comprimento sobre a projeção horizontal")],
            Value = force,
            Unit = "kN",
            Norm = Aisc360.Ref("Apêndice 6, 6.3.2a"),
        });
        var e = steel.E;
        var provided = e * q.Area / length * Math.Pow(reach / length, 2);
        var required = 10 * mr / (0.75 * lbr * h0);
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.rigidez",
            Title = "Rigidez do travamento nodal",
            Formula = "β_br = 10·M_r·C_d/(φ·L_br·h_o) ≤ E·A/L·(a/L)²",
            Symbols = [new("β_br", required, "kN/m", "rigidez exigida, φ = 0,75"), new("L_br", lbr, "m", "trecho destravado ao lado do nó"),
                new("k", provided, "kN/m", "rigidez axial da cantoneira na direção do travamento")],
            Value = provided,
            Unit = "kN/m",
            Norm = Aisc360.Ref("Apêndice 6, 6.3.2a"),
            Comment = "Sem a flexibilidade da terça nem da chapa; a rigidez da terça à flexão pode governar em vão grande.",
            Verdict = new TrailVerdict(provided >= required, required / provided),
        });

        var shortVertical = a.A <= a.B;
        var angle = shortVertical
            ? new BuiltUpSections.Angle(q.Area, q.Ix, q.Iy, q.CentroidX, q.CentroidY, q.J, a.A, a.B, a.T, q.Rmin)
            : new BuiltUpSections.Angle(q.Area, q.Iy, q.Ix, q.CentroidY, q.CentroidX, q.J, a.B, a.A, a.T, q.Rmin);
        root.Add(Nbr8800Compression.SingleAngle(angle, length, steel, axialForce: force).Trail.Titled("Cantoneira comprimida"));
        // A força do travamento troca de sentido; tracionada, a cantoneira presa por um parafuso numa aba (5.2.3 e 5.2.5).
        // shortcut: C_t = 0,60 (AISC 360-22, Tab. D3.1, caso 8, o menor tabelado; a NBR não dá valor para um parafuso),
        // trocar se a mão-francesa passar a ter dois parafusos.
        var net = q.Area - Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(l.Bolt, HoleKind.Standard).Width) * a.T;
        root.Add(Nbr8800Connections.ElementTension(q.Area, 0.60 * net, steel, force: force).Trail.Titled("Cantoneira tracionada"));
        var bolt = ConnectionMaterials.Bolt(BracingDesign.Grade);
        root.Add(Nbr8800Connections.BoltShear(l.Bolt, bolt, true, 1, force: force).Trail.Titled("Parafuso, corte simples"));
        var clear = l.Edge - Nbr8800Connections.Hole(l.Bolt, HoleKind.Standard).Width / 2;
        root.Add(Nbr8800Connections.Bearing(clear, l.Bolt, a.T, steel, force: force).Trail.Titled("Pressão de contato na cantoneira"));
        var web = purlinDepth is { } pd ? pd / 2 - Nbr8800Connections.Hole(l.Bolt, HoleKind.Standard).Width / 2 : clear;
        root.Add(Nbr8800Connections.Bearing(web, l.Bolt, purlinWeb, ConnectionMaterials.Steel(purlinSteel), force: force).Trail.Titled("Pressão de contato na alma da terça"));
        root.Add(Nbr8800Connections.Bearing(clear, l.Bolt, FlyBraceLayout.Fin, steel, force: force).Trail.Titled("Pressão de contato na chapa da mesa inferior"));
        return Parts.Close(root);
    }

    /// <summary>A menor cantoneira (parafuso de 16 mm) que passa; a maior, se nenhuma passar.</summary>
    public static FlyBraceLayout Size(double length, double reach, double h0, double moment, double lbr, double purlinWeb, ConnectionSteel purlinSteel, double? purlinDepth = null)
    {
        FlyBraceLayout? last = null;
        foreach (var angle in Angles)
        {
            last = new FlyBraceLayout(angle, 0.016);
            if (Check(last, length, reach, h0, moment, lbr, purlinWeb, purlinSteel, purlinDepth: purlinDepth).Verdict!.Ok)
            {
                return last;
            }
        }

        return last!;
    }

    /// <summary>
    /// Maior momento negativo (mesa inferior comprimida) da barra <paramref name="m"/> na ponta do nó, nas combinações
    /// últimas: a combinação e o momento (kN·m, ≤ 0); zero se a mesa inferior não comprime ali.
    /// </summary>
    public static (string Combination, double Moment) Hogging(IDesignForces forces, Member m, int node)
    {
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(m);
        var worst = (Combination: "", Moment: 0.0);
        foreach (var c in forces.Combinations.Where(c => c.Ultimate))
        {
            var stations = forces.Stations(m.Id, c.Name);
            if (stations.Count == 0)
            {
                continue;
            }

            var end = m.Start.Id == node ? stations.MinBy(s => s.X)! : stations.MaxBy(s => s.X)!;
            if (end.My < worst.Moment)
            {
                worst = (c.Name, end.My);
            }
        }

        return worst;
    }

    internal static CatalogProfile Profile(string designation) =>
        ProfileCatalogs.FindAll(designation).FirstOrDefault() ?? throw new ArgumentException($"Cantoneira {designation} fora do catálogo.");
}
