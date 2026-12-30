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
    double Eccentricity = 0, double Modulus = 0)
{
    /// <summary>Cosseno do ângulo com o banzo, com sinal.</summary>
    public double Cos { get; init; }

    /// <summary>Comprimento do rasgo de solda na chapa que prolonga a aba, ao longo da barra (m); zero sem chapa.</summary>
    public double Notch { get; init; }

    /// <summary>Largura útil da chapa dos dois lados do rasgo, no fundo dele (m).</summary>
    public double PlateWidth { get; init; }

    /// <summary>x do meio U (uma aba e meia alma) ao plano de fora da aba, para o C_t do U soldado pelas duas abas.</summary>
    internal double HalfCentroid => Section.Width / 2 * (Section.Width / 4) / (Section.Width / 2 + Section.Depth);

    /// <summary>
    /// C_t da barra soldada nas chapas pelas duas abas: 1 − 1,2·x/L do meio U, com a expressão da cantoneira (a favor da
    /// segurança), até 0,9 e não menor que a parte das abas na área, porque o cordão da borda da chapa atravessa a aba inteira.
    /// </summary>
    internal double NetCoefficient => Math.Clamp(1 - 1.2 * HalfCentroid / Notch, Math.Min(0.9, 2 * Section.Depth * Section.Thickness / Section.Area), 0.9);
}

/// <summary>
/// Nó soldado de treliça leve de U formado a frio (<see cref="BracingTemplates.ChannelJoint"/>), pela NBR 14762:2010: cada
/// barra de alma passa a força normal ao banzo por dois filetes ao longo da borda das abas dele, tomados como paralelos
/// à força (10.2.3-a, o menor dos casos, a favor da segurança); na tração, a ruptura da barra conta só as abas soldadas
/// (9.6.2, área dos elementos ligados, C_t = 1); a aba do banzo leva, em cortante no plano dela, a componente da barra
/// normal ao banzo (9.8.3 com k_v = 1,2, borda livre). Com chapas prolongando as abas (<see cref="ChannelPlate"/>), o cordão
/// é o da borda e do rasgo da chapa, a ruptura da barra leva o C_t das soldas longitudinais, a cortante conta a aba com a
/// chapa, e a seção soldada na borda da aba leva a normal, a cortante e o momento das forças das barras.
/// </summary>
public static class ChannelJointDesign
{
    private const string Prefix = "ligacao.no-u";

    public static CalcStep Check(BraceSection chord, ConnectionSteel chordSteel, IReadOnlyList<ChannelWebForce> webs, int id = 0, ChannelPlate? plate = null)
    {
        ArgumentNullException.ThrowIfNull(chord);
        ArgumentNullException.ThrowIfNull(webs);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: nó soldado de treliça de U (barras encaixadas no banzo{(plate is null ? "" : ", com chapas prolongando as abas")})" };
        var cst = ConnectionMaterials.Steel(chordSteel);
        // Peça em que as barras são soldadas: a aba do banzo ou a chapa que a prolonga.
        var (edge, edgeSteel) = plate is null ? (chord.Thickness, cst) : (plate.Thickness, ConnectionMaterials.Steel(BracingDesign.Steel));
        foreach (var w in webs)
        {
            var bst = ConnectionMaterials.Steel(w.Steel);
            var n = Math.Max(w.Tension, w.Compression);
            var side = new CalcStep { Id = $"{Prefix}.barra", Title = $"Barra {w.Id} ({(w.Tension >= w.Compression ? "tração" : "compressão")} {n:0.0} kN)" };
            var t = Math.Min(edge, w.Section.Thickness);
            var baseSteel = bst.Fu <= edgeSteel.Fu ? bst : edgeSteel;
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
                    .Titled(plate is null ? "Filete na borda de cada aba do banzo (N/2 por cordão)" : "Filete na borda e no rasgo de cada chapa (N/2 por chapa)"));
            }

            if (w.Tension > 1e-9 && plate is not null)
            {
                side.Add(Nbr14762Members.Tension(w.Section.Area, w.Section.Area, w.Section.Area, w.NetCoefficient, bst, w.Tension)
                    .Titled("Barra à tração na ligação (soldada nas duas abas, C_t = 1 − 1,2·x/L do rasgo)"));
            }
            else if (w.Tension > 1e-9)
            {
                var connected = 2 * w.Section.Depth * w.Section.Thickness;
                side.Add(Nbr14762Members.Tension(w.Section.Area, w.Section.Area, connected, 1, bst, w.Tension).Titled("Barra à tração na ligação (só as abas soldadas)"));
            }

            if (plate is not null)
            {
                // Dos cordões, só o do fundo do rasgo entrega a força abaixo desta seção; contá-lo aqui fica a favor da segurança.
                var rd = w.PlateWidth * plate.Thickness * edgeSteel.Fy / 1.10;
                side.Add(new CalcStep
                {
                    Id = $"{Prefix}.chapa-rasgo",
                    Title = "Chapa dos dois lados do rasgo, no fundo dele (N/2 por chapa)",
                    Formula = "N_Rd = b_ef·t·f_y/1,10",
                    Symbols = [new("b_ef", w.PlateWidth, "m", "espalhamento de 30° ao longo do rasgo, até a ponta da chapa ou o meio do caminho ao rasgo vizinho"),
                        new("t", plate.Thickness, "m", "chapa"), new("f_y", edgeSteel.Fy, "kN/m²", "aço da chapa")],
                    Value = rd,
                    Unit = "kN",
                    Norm = Nbr14762.Ref("9.6.2"),
                    Verdict = new TrailVerdict(n / 2 <= rd, rd > 0 ? n / 2 / rd : 99),
                });
            }

            if (w.Modulus > 0)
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

        static double Force(ChannelWebForce w) => Math.Max(w.Tension, w.Compression);
        var shear = webs.Max(w => Force(w) * w.Sin);
        var flat = chord.Depth - 2 * chord.Thickness;
        if (plate is null)
        {
            root.Add(Nbr14762Members.Shear(flat, chord.Thickness, cst, shear: shear / 2, bucklingCoefficient: 1.2)
                .Titled("Aba do banzo à cortante no plano dela (componente normal ao banzo, metade em cada aba)"));
            return Parts.Close(root);
        }

        var thin = Math.Min(chord.Thickness, plate.Thickness);
        var weak = cst.Fy <= edgeSteel.Fy ? cst : edgeSteel;
        root.Add(Nbr14762Members.Shear(flat + plate.Height, thin, weak, shear: shear / 2, bucklingCoefficient: 1.2)
            .Titled("Aba do banzo com a chapa à cortante, entre as barras (componente normal ao banzo, metade em cada lado)"));
        // No rasgo sobra a aba e a faixa inteira; ali, metade da força da barra já saiu para o outro lado.
        var left = webs.MaxBy(w => Force(w) * w.Sin)!;
        root.Add(Nbr14762Members.Shear(flat + plate.Height - webs.Max(w => w.Notch * w.Sin), thin, weak, shear: Force(left) * left.Sin / 4, bucklingCoefficient: 1.2)
            .Titled("Aba do banzo com a chapa à cortante, no fundo do rasgo (metade da barra de cada lado dele)"));
        root.Add(Root(chord, webs, plate, thin, weak));
        return Parts.Close(root);
    }

    /// <summary>
    /// Seção da chapa na borda da aba (solda de topo com penetração total, que iguala o metal-base): cada força passa pelo ponto
    /// em que o eixo da barra cruza a borda. As cortantes das barras se somam em módulo, e a normal é a da mais carregada, com
    /// os momentos também somados: a favor da segurança, porque as máximas não são simultâneas.
    /// </summary>
    private static CalcStep Root(BraceSection chord, IReadOnlyList<ChannelWebForce> webs, ChannelPlate plate, double thin, SteelGrade steel)
    {
        static double Half(ChannelWebForce w) => Math.Max(w.Tension, w.Compression) / 2;
        var middle = plate.Start + plate.Length / 2;
        var v = webs.Sum(w => Half(w) * Math.Abs(w.Cos));
        var n = webs.Max(w => Half(w) * w.Sin);
        var m = webs.Sum(w => Half(w) * w.Sin * Math.Abs((chord.Depth - chord.Eccentricity) * w.Cos / w.Sin - middle));
        var area = plate.Length * thin;
        var (sigma, tau) = (n / area + 6 * m / (area * plate.Length), 1.5 * v / area);
        var stress = Math.Sqrt(sigma * sigma + 3 * tau * tau);
        var limit = steel.Fy / 1.10;
        return new CalcStep
        {
            Id = $"{Prefix}.chapa",
            Title = "Chapa na borda da aba do banzo, soldada de topo com penetração total (por chapa)",
            Formula = "√(σ² + 3·τ²) ≤ f_y/1,10; σ = N/(L·t) + 6·M/(L²·t); τ = 1,5·V/(L·t)",
            Symbols = [new("L", plate.Length, "m", "comprimento da chapa ao longo do banzo"), new("t", thin, "m", "menor espessura, da aba ou da chapa"),
                new("N", n, "kN", "maior componente normal ao banzo, metade em cada chapa"), new("V", v, "kN", "soma das componentes ao longo do banzo"),
                new("M", m, "kN·m", "das componentes normais em relação ao meio da chapa"), new("f_y/1,10", limit, "kN/m²", "resistência")],
            Value = stress,
            Unit = "kN/m²",
            Norm = Nbr14762.Ref("10.2.2"),
            Verdict = new TrailVerdict(stress <= limit, stress / limit),
        };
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
