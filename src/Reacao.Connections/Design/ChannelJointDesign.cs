using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;

namespace Reacao.Connections.Design;

/// <summary>Barra de alma do nó de treliça de U, com o seno do ângulo com o banzo e as forças normais de cálculo.</summary>
/// <remarks>
/// <see cref="Eccentricity"/>: distância do centro do cordão ao eixo da barra (m), no plano da treliça; <see cref="Modulus"/>:
/// módulo elástico da seção da barra à flexão nesse plano (m³). Com os dois, a ponta leva M = N·e (9.9).
/// </remarks>
public sealed record ChannelWebForce(int Id, BraceSection Section, ConnectionSteel Steel, double Sin, ChannelWeb Web, double Tension, double Compression,
    double Eccentricity = 0, double Modulus = 0);

/// <summary>
/// Nó soldado de treliça leve de U formado a frio (<see cref="BracingTemplates.ChannelJoint"/>), pela NBR 14762:2010: cada
/// barra de alma passa a força normal ao banzo por dois filetes ao longo da borda das abas dele, tomados como paralelos
/// à força (10.2.3-a, o menor dos casos, a favor da segurança); na tração, a ruptura da barra conta só as abas soldadas
/// (9.6.2, área dos elementos ligados, C_t = 1); a aba do banzo leva, em cortante no plano dela, a componente da barra
/// normal ao banzo (9.8.3 com k_v = 1,2, borda livre).
/// </summary>
public static class ChannelJointDesign
{
    private const string Prefix = "ligacao.no-u";

    public static CalcStep Check(BraceSection chord, ConnectionSteel chordSteel, IReadOnlyList<ChannelWebForce> webs, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(chord);
        ArgumentNullException.ThrowIfNull(webs);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: nó soldado de treliça de U (barras encaixadas no banzo)" };
        var cst = ConnectionMaterials.Steel(chordSteel);
        foreach (var w in webs)
        {
            var bst = ConnectionMaterials.Steel(w.Steel);
            var n = Math.Max(w.Tension, w.Compression);
            var side = new CalcStep { Id = $"{Prefix}.barra", Title = $"Barra {w.Id} ({(w.Tension >= w.Compression ? "tração" : "compressão")} {n:0.0} kN)" };
            var t = Math.Min(chord.Thickness, w.Section.Thickness);
            var baseSteel = bst.Fu <= cst.Fu ? bst : cst;
            if (!(w.Web.WeldLength > 1e-4))
            {
                side.Add(new CalcStep
                {
                    Id = $"{Prefix}.sem-solda",
                    Title = "Barra sem trecho livre na aba do banzo",
                    Comment = "As barras vizinhas cobrem toda a borda da aba: afaste os nós no modelo (excentricidade) ou use chapa de nó.",
                    Verdict = new TrailVerdict(false, 99),
                });
            }
            else
            {
                side.Add(Nbr14762Connections.FilletWeld(w.Web.WeldLength, t, baseSteel, BracingDesign.Fw, w.Web.Leg, true, n / 2).Trail
                    .Titled("Filete na borda de cada aba do banzo (N/2 por cordão)"));
            }

            if (w.Tension > 1e-9)
            {
                var connected = 2 * w.Section.Depth * w.Section.Thickness;
                side.Add(Nbr14762Members.Tension(w.Section.Area, w.Section.Area, connected, 1, bst, w.Tension).Titled("Barra à tração na ligação (só as abas soldadas)"));
            }

            if (w.Eccentricity > 1e-4 && w.Modulus > 0)
            {
                // Seção da ponta, sem flambagem (a barra inteira é verificada à parte), com M = N·e da mesma combinação.
                // shortcut: módulo bruto e sem reserva inelástica; usar W_ef das abas comprimidas se a folga ficar curta.
                var tension = w.Tension >= w.Compression;
                var (gamma, nrd) = tension ? (1.10, w.Section.Area * bst.Fy / 1.10) : (1.20, w.Section.Area * bst.Fy / 1.20);
                var mrd = w.Modulus * bst.Fy / 1.10;
                var m = n * w.Eccentricity;
                var u = n / nrd + m / mrd;
                side.Add(new CalcStep
                {
                    Id = $"{Prefix}.excentricidade",
                    Title = "Ponta da barra com o momento do cordão fora do eixo (M = N·e)",
                    Formula = "N_Sd/N_Rd + N_Sd·e/M_Rd ≤ 1; N_Rd = A·f_y/γ; M_Rd = W·f_y/1,10",
                    Symbols = [new("e", w.Eccentricity, "m", "do centro do cordão ao eixo da barra"), new("M_Sd", m, "kN·m", "N·e"),
                        new("N_Rd", nrd, "kN", $"seção bruta, γ = {gamma:0.00}"), new("M_Rd", mrd, "kN·m", "módulo elástico no plano da treliça")],
                    Value = u,
                    Norm = Nbr14762.Ref("9.9"),
                    Verdict = new TrailVerdict(u <= 1, u),
                });
            }

            root.Add(Parts.Close(side));
        }

        var shear = webs.Max(w => Math.Max(w.Tension, w.Compression) * w.Sin);
        var flat = chord.Depth - 2 * chord.Thickness;
        root.Add(Nbr14762Members.Shear(flat, chord.Thickness, cst, shear: shear / 2, bucklingCoefficient: 1.2)
            .Titled("Aba do banzo à cortante no plano dela (componente normal ao banzo, metade em cada aba)"));
        return Parts.Close(root);
    }
}

/// <summary>
/// Ponta do banzo U deitado soldada em todo o contorno no pilar (<see cref="BracingTemplates.ChannelEnd"/>), pela NBR
/// 14762:2010: o filete leva a resultante da normal e das cortantes da ponta distribuída no contorno, tomado como paralelo
/// à força (10.2.3-a, a favor da segurança); a cortante vertical vai às abas e a horizontal à alma do banzo (9.8.3).
/// </summary>
public static class ChannelEndDesign
{
    private const string Prefix = "ligacao.ponta-u";

    /// <param name="resultant">Maior √(N² + V_y² + V_z²) da ponta nas combinações últimas.</param>
    /// <param name="vWeb">Maior cortante no plano da alma do banzo (horizontal).</param>
    /// <param name="vFlanges">Maior cortante normal à alma do banzo (vertical), levada pelas duas abas.</param>
    public static CalcStep Check(BraceSection chord, ConnectionSteel chordSteel, double leg, double contour, double resultant, double vWeb, double vFlanges, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(chord);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: ponta do U soldada no pilar" };
        var st = ConnectionMaterials.Steel(chordSteel);
        root.Add(Nbr14762Connections.FilletWeld(contour, chord.Thickness, st, BracingDesign.Fw, leg, true, resultant).Trail
            .Titled("Filete em todo o contorno da ponta do U (resultante)"));
        root.Add(Nbr14762Members.Shear(chord.Width - 2 * chord.Thickness, chord.Thickness, st, shear: vWeb).Titled("Alma do banzo à cortante horizontal"));
        root.Add(Nbr14762Members.Shear(chord.Depth - 2 * chord.Thickness, chord.Thickness, st, shear: vFlanges / 2, bucklingCoefficient: 1.2)
            .Titled("Abas do banzo à cortante vertical (metade em cada)"));
        return Parts.Close(root);
    }
}
