using Reacao.Codes;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Terça de tubo retangular deitada sobre banzo de tubo circular, soldada direto (m, kN). A face de baixo da terça toca o
/// banzo numa linha ao longo do eixo dele, do comprimento <paramref name="Contact"/> (a largura da terça); dois filetes
/// de perna <paramref name="WeldLeg"/> ao longo dessa linha.
/// </summary>
public sealed record TubePurlinLayout(double Contact, double WeldLeg);

/// <summary>
/// Terça RHS apoiada no banzo CHS: a reação entra na parede do banzo como uma chapa longitudinal soldada nele, EN
/// 1993-1-8:2005, tabela 7.5 (N_Rd = 5·k_p·f_y0·t₀²·(1 + 0,25·η)/γ_a1, η = comprimento/d₀), com γ_a1 = 1,10 no lugar de
/// γ_M5. A solda leva a resultante de reação, axial e cortante lateral.
/// </summary>
public static class TubePurlinDesign
{
    private static readonly NormReference En = new("EN 1993-1-8", "2005", "7.4.2", "Tabela 7.5");

    /// <summary>Verifica o apoio: banzo d₀ × t₀ de aço <paramref name="chordSteel"/>, maior compressão no banzo e esforços da terça (kN).</summary>
    public static CalcStep Check(double d0, double t0, double chordArea, ConnectionSteel chordSteel, double chordCompression, TubePurlinLayout l,
        double reaction, double axial, double lateral, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(l);
        var fy0 = ConnectionMaterials.Steel(chordSteel).Fy;
        var root = new CalcStep { Id = "ligacao.terca-tubo", Title = $"Ligação {id}: terça de tubo sobre banzo circular" };
        var kp = TubeJointDesign.Kp(chordCompression / chordArea / fy0);
        var eta = l.Contact / d0;
        var face = 5 * kp * fy0 * t0 * t0 * (1 + 0.25 * eta) / Nbr8800.GammaA1;
        var slender = d0 / t0;
        root.Add(new CalcStep
        {
            Id = "ligacao.terca-tubo.face",
            Title = "Plastificação da face do banzo sob a terça",
            Formula = "N_Rd = 5·k_p·f_y0·t₀²·(1 + 0,25·η)/γ_a1",
            Symbols = new[]
            {
                new TrailSymbol("η", eta, "", "contato/d₀"), new TrailSymbol("k_p", kp, "", "compressão no banzo"),
                new TrailSymbol("d₀/t₀", slender, "", "até 50"), new TrailSymbol("N_Sd", reaction, "kN", "reação da terça"),
            },
            Value = face,
            Unit = "kN",
            Norm = En,
            Comment = slender > 50 ? "Banzo esbelto demais (d₀/t₀ > 50): fora do domínio da tabela." : null,
            Verdict = new TrailVerdict(reaction <= face && slender <= 50, Math.Max(reaction / face, slender > 50 ? slender / 50 : 0)),
        });

        // shortcut: a fresta entre a face plana e o tubo vira dois filetes ao longo do contato; tratar como solda de bisel curvo se pedirem.
        var force = Math.Sqrt(reaction * reaction + axial * axial + lateral * lateral);
        root.Add(Nbr8800Connections.FilletWeld(l.WeldLeg, 2 * l.Contact, BracingDesign.Fw, force: force).Trail.Titled("Solda da terça no banzo"));
        return Parts.Close(root);
    }

    /// <summary>
    /// Terça de tubo retangular soldada direto na mesa de viga I: os dois filetes ao longo da largura da mesa, com a
    /// resultante de reação, axial e cortante lateral, e a mesa à flexão local (NBR 8800:2024, 5.7.2), que a sucção puxa na
    /// largura toda. <paramref name="end"/>: distância da terça à ponta da viga; <paramref name="wall"/>: espessura e f_y da
    /// parede da terça, para a largura efetiva da solda (<see cref="FlangeContact"/>).
    /// </summary>
    // shortcut: a reação entra em módulo, também quando empurra a mesa (a favor da segurança); separar o sinal se reprovar à toa.
    public static CalcStep CheckOnFlange(TubePurlinLayout l, double reaction, double axial, double lateral, int id = 0, ISection? chord = null, SteelGrade? steel = null, double end = double.PositiveInfinity,
        (double Thickness, double Fy)? wall = null)
    {
        ArgumentNullException.ThrowIfNull(l);
        var root = new CalcStep { Id = "ligacao.terca-tubo", Title = $"Ligação {id}: terça de tubo sobre a mesa da viga" };
        var force = Math.Sqrt(reaction * reaction + axial * axial + lateral * lateral);
        var width = chord is not null && steel is not null && wall is { } w ? FlangeContact(l.Contact, chord.Tw, chord.Tf, steel.Fy, w.Thickness, w.Fy) : l.Contact;
        if (width < l.Contact)
        {
            root.Add(new CalcStep
            {
                Id = "ligacao.terca-tubo.largura", Title = "Largura efetiva da solda na mesa sem enrijecedor", Formula = "b_eff = t_w + 7·k·t_f ≤ b_f; k = (t_f/t_p)·(f_y,f/f_y,p) ≤ 1",
                Value = width, Unit = "m", Norm = new("EN 1993-1-8", "2005", "4.10(2)"),
                Comment = "A mesa só é rígida perto da alma: fora dessa largura a solda quase não leva força.",
            });
        }

        root.Add(Nbr8800Connections.FilletWeld(l.WeldLeg, 2 * width, BracingDesign.Fw, force: force).Trail.Titled("Solda da terça na mesa"));
        if (chord is not null && steel is not null)
        {
            root.Add(Nbr8800LocalForces.FlangeBending(chord, steel, l.Contact, end, Math.Abs(reaction)).Titled("Flexão local da mesa da viga sob a terça"));
        }

        return Parts.Close(root);
    }

    /// <summary>Largura da mesa do I que leva a solda transversal da parede da terça, sem enrijecedor: EN 1993-1-8:2005, 4.10(2), com s = 0 (sem o raio de laminação, a favor da segurança).</summary>
    internal static double FlangeContact(double contact, double tw, double tf, double chordFy, double wall, double wallFy) =>
        Math.Min(contact, tw + 7 * Math.Min(1, tf / wall * chordFy / wallFy) * tf);

    /// <summary>Filete de 4 a 8 mm, até 1,5 vez a parede da terça: o menor que passa, senão o maior.</summary>
    public static double WeldLeg(double contact, double thickness, double force)
    {
        var legs = new[] { 0.004, 0.005, 0.006, 0.008 }.Where(a => a <= Math.Max(0.004, 1.5 * thickness)).ToList();
        return legs.FirstOrDefault(a => Nbr8800Connections.FilletWeld(a, 2 * contact, BracingDesign.Fw, force: force).Trail.Verdict!.Ok, legs[^1]);
    }
}
