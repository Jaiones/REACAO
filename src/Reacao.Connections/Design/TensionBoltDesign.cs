using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Barra chata com parafuso de tração ("Flat bracing with tension bolt" do Revit): a ponta da barra é soldada pelas bordas
/// entre as abas de um estribo em U; o fundo do U e um batente soldado na cartela são atravessados por um parafuso no eixo
/// da barra, que puxa a barra (serve também para esticá-la). A cartela é soldada no apoio.
/// </summary>
/// <param name="Diameter">d_b do parafuso, no eixo da barra.</param>
/// <param name="Gusset">Espessura da cartela.</param>
/// <param name="SupportWeldLeg">Perna do filete duplo da cartela no apoio.</param>
/// <param name="Stop">Espessura do batente (chapa perpendicular à barra, soldada na cartela).</param>
/// <param name="StopWidth">Largura do batente, no plano da cartela.</param>
/// <param name="StopWeldLeg">Perna do filete do batente na cartela, nas duas faces.</param>
/// <param name="Bracket">Espessura do estribo em U (fundo e abas).</param>
/// <param name="BracketHeight">Altura do estribo, perpendicular à cartela, centrada no eixo da barra.</param>
/// <param name="BracketWeldLeg">Perna do filete das abas do U nas bordas da barra.</param>
/// <param name="BracketWeldLength">Comprimento desse filete, em cada borda.</param>
/// <param name="Gap">Folga entre o batente e o fundo do U (curso para esticar a barra).</param>
public sealed record TensionBoltLayout(double Diameter, double Gusset, double SupportWeldLeg, double Stop, double StopWidth, double StopWeldLeg,
    double Bracket, double BracketHeight, double BracketWeldLeg, double BracketWeldLength, double Gap)
{
    /// <summary>Do eixo da barra (e do parafuso) à face da cartela: meia altura do U mais 2 mm de folga.</summary>
    public double Arm => BracketHeight / 2 + 0.002;
}

/// <summary>Verificação da barra chata com parafuso de tração pela NBR 8800:2024.</summary>
public static class TensionBoltDesign
{
    private const string Prefix = "ligacao.parafuso-tracao";

    /// <summary>
    /// Medidas usuais (editáveis): parafuso de 16 mm (20 mm com barra de 75 mm ou mais), cartela de 8 mm, batente de 19 mm da
    /// largura do U, estribo de 25 mm (o fundo trabalha à flexão; passa com a mínima de 45 kN de 6.1.5.2) com altura 3·d, filetes de 6 mm, 100 mm de solda em cada borda
    /// e 30 mm de folga.
    /// </summary>
    public static TensionBoltLayout Default(double width)
    {
        var d = width >= 0.075 - 1e-9 ? 0.020 : 0.016;
        var tu = 0.025;
        return new TensionBoltLayout(d, 0.008, 0.006, 0.019, width + 2 * tu, 0.006, tu, 3 * d, 0.006, 0.100, 0.030);
    }

    /// <summary>
    /// Verifica para a tração N (kN) da barra chata b × t. A compressão não passa pelo parafuso: com compressão a ligação
    /// reprova e diz por quê. Parafuso à tração (6.3.3.1); batente em balanço da face da cartela ao eixo do parafuso, com o
    /// furo descontado (M = N·e, Z = (b_s − d_f)·t_s²/4, 5.4.2 da seção retangular) e seus dois filetes (N/2 ao longo e o
    /// binário N·e/t_s, resultante por cordão; 6.2.5); fundo do U biapoiado nas abas com N no meio (M = N·(b + t_u)/4); abas
    /// do U à tração (5.2) e seus filetes nas bordas da barra (6.2.5); barra chata à tração com C_t das duas bordas soldadas
    /// (5.2.5-d); cartela à tração na largura do batente e filete duplo da cartela no apoio.
    /// </summary>
    public static CalcStep Check(TensionBoltLayout k, double width, double thickness, double supportWeld, ConnectionSteel braceSteel, double tension, double compression, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(k);
        if (!(tension >= 0) || !(compression >= 0) || !(width > 0) || !(thickness > 0))
        {
            throw new ArgumentException("Tração e compressão positivas e barra com largura e espessura.");
        }

        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: barra chata com parafuso de tração" };
        var plate = ConnectionMaterials.Steel(BracingDesign.Steel);
        var bar = ConnectionMaterials.Steel(braceSteel);
        var n = tension;
        if (compression > 1e-6)
        {
            root.Add(new CalcStep
            {
                Id = Prefix + ".compressao",
                Title = "Compressão na barra de tração",
                Value = compression,
                Unit = "kN",
                Comment = "O parafuso de tração só puxa: marque a barra como tirante (só tração) ou use cartela parafusada.",
                Verdict = new TrailVerdict(false, 99),
            });
        }

        root.Add(Nbr8800Connections.BoltTension(k.Diameter, ConnectionMaterials.Bolt(BracingDesign.Grade), force: n).Trail.Titled("Parafuso de tração"));

        var hole = Nbr8800Connections.Hole(k.Diameter, HoleKind.Standard).Width;
        var e = k.Arm;
        CalcStep Bending(string idSuffix, string title, string formula, double m, double w, double t) => new()
        {
            Id = $"{Prefix}.{idSuffix}",
            Title = title,
            Formula = formula,
            Symbols = new[] { new TrailSymbol("M_Sd", m, "kN·m", "solicitante"), new TrailSymbol("b", w, "m", "largura sem o furo"), new TrailSymbol("t", t, "m", "espessura") },
            Value = w * t * t / 4 * plate.Fy / Nbr8800.GammaA1,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("5.4.2"),
            Verdict = new TrailVerdict(m <= w * t * t / 4 * plate.Fy / Nbr8800.GammaA1, m / (w * t * t / 4 * plate.Fy / Nbr8800.GammaA1)),
        };

        root.Add(Bending("batente", "Batente à flexão, junto à cartela", "M_Sd = N·e ≤ (b_s − d_f)·t_s²/4·f_y/γ_a1", n * e, k.StopWidth - hole, k.Stop));
        var cord = Math.Sqrt(Math.Pow(n / 2, 2) + Math.Pow(n * e / k.Stop, 2));
        root.Add(Nbr8800Connections.FilletWeld(k.StopWeldLeg, Nbr8800Connections.FilletEffectiveLength(k.StopWidth, k.StopWeldLeg), BracingDesign.Fw, force: cord).Trail
            .Titled("Solda do batente na cartela, por cordão (N/2 e o binário N·e/t_s)"));
        root.Add(Bending("fundo", "Fundo do U à flexão", "M_Sd = N·(b + t_u)/4 ≤ (h_u − d_f)·t_u²/4·f_y/γ_a1", n * (width + k.Bracket) / 4, k.BracketHeight - hole, k.Bracket));
        root.Add(Nbr8800Tension.Resistance(k.BracketHeight * k.Bracket, k.BracketHeight * k.Bracket, 1, plate, n / 2).Trail.Titled("Aba do U à tração"));
        root.Add(Nbr8800Connections.FilletWeld(k.BracketWeldLeg, Nbr8800Connections.FilletEffectiveLength(k.BracketWeldLength, k.BracketWeldLeg), BracingDesign.Fw, force: n / 2).Trail
            .Titled("Solda da aba do U na borda da barra, por cordão"));
        var area = width * thickness;
        root.Add(Nbr8800Tension.Resistance(area, area, Nbr8800Tension.CtPlate(k.BracketWeldLength, width, thickness), bar, n).Trail.Titled("Barra chata à tração junto à solda"));
        root.Add(Nbr8800Tension.Resistance(k.StopWidth * k.Gusset, k.StopWidth * k.Gusset, 1, plate, n).Trail.Titled("Cartela à tração, na largura do batente"));
        if (k.SupportWeldLeg > 0 && supportWeld > 0)
        {
            root.Add(Nbr8800Connections.FilletWeld(k.SupportWeldLeg, Nbr8800Connections.FilletEffectiveLength(supportWeld, k.SupportWeldLeg), BracingDesign.Fw, force: n / 2).Trail
                .Titled("Solda da cartela no apoio, por cordão (resultante)"));
        }

        return Parts.Close(root);
    }
}
