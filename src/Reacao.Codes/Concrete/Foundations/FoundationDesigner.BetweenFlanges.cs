using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

public static partial class FoundationDesigner
{
    /// <summary>
    /// Sapata isolada sob pilar em U: a faixa de 1 m entre as pontas das mesas trabalha como viga invertida, apoiada nos eixos das duas mesas e com as abas em
    /// balanço, M = pmáx·ℓ²/8 − (M1 + M2)/2 + (M1 − M2)²/(2·pmáx·ℓ²), Mi = pmín·ci²/2. A alma, que também segura a faixa, não conta (a favor da segurança). Com M &gt; 0
    /// a tração é em cima: concreto simples (24.5.2) ou armadura de flexão (17.2.2), e a cortante a d/2 da mesa sem estribos (19.4.1).
    /// </summary>
    private static void BetweenFlanges(FootingData f, IReadOnlyList<FoundationLoad> loads, ConcreteDesignParameters concrete, List<MemberCheck> checks, List<CriteriaIssue> notes)
    {
        if (f.Flanges is not { } flanges || loads.Count == 0)
            return;
        var (length, width, at, dir) = flanges.AlongA ? (f.A, f.B, f.ColumnA, "a") : (f.B, f.A, f.ColumnB, "b");
        var span = flanges.Second - flanges.First;
        var (c1, c2) = (Math.Max(length / 2 + at + flanges.First, 0), Math.Max(length / 2 - at - flanges.Second, 0));
        var worst = loads.Select(l =>
        {
            var high = Equivalent(f, l) / (f.A * f.B);
            // A menor pressão da distribuição plana, no canto oposto; zero com a base descolada.
            var low = Math.Clamp(2 * l.N / (f.A * f.B) - high, 0, high);
            var (m1, m2) = (low * c1 * c1 / 2, low * c2 * c2 / 2);
            return (Load: l, High: high, Low: low, Md: high * span * span / 8 - (m1 + m2) / 2 + (m1 - m2) * (m1 - m2) / (2 * high * span * span));
        }).MaxBy(x => x.Md);
        if (!(worst.Md > 1e-6))
            return;

        // Na piramidal a mesa do topo acompanha a caixa do pilar: entre as mesas a altura é a cheia.
        var plain = f.PlainConcreteAllowed && f.FckMPa <= 40 ? 0.85 * 0.7 * concrete.Fctm / (1.2 * 1.4) * f.H * f.H / 6 : 0;
        var (need, use) = (0.0, plain > 0 ? worst.Md / plain : double.PositiveInfinity);
        if (use > 1)
        {
            try
            {
                var r = RectangularBeamFlexure.DesignSingly(1, f.H, f.D, worst.Md, concrete);
                (need, use) = (Math.Max(r.AsRequired, r.AsMin), r.X / r.XLimit);
            }
            catch (ArgumentException) { (need, use) = (double.NaN, double.PositiveInfinity); } // pede armadura de compressão: reprova
        }

        double Total(string side) => side == dir ? need * width * 1e4 : 0;
        checks.Add(new("FLEXAO_ENTRE_MESAS", "Sapata entre as mesas do pilar em U", Norm with { Item = need > 0 ? "17.2.2 e 22.6.4.1.3" : "24.5.2.1 e 24.5.2.2" }, worst.Load.Combination, 0, use,
            Step("FLEXAO_ENTRE_MESAS", $"Faixa de 1 m na direção de {dir}, apoiada nas mesas, com tração em cima", need > 0 ? "x ≤ x,lim" : "Md ≤ σct,Rd·W", use,
                Sym("ℓ", span, "m", "entre os eixos das mesas"), Sym("c1", c1, "m", "aba além do eixo de uma mesa"), Sym("c2", c2, "m", "aba além do eixo da outra"),
                Sym("pmáx", worst.High, "kPa", "maior pressão no solo sem o peso da sapata, no vão"), Sym("pmín", worst.Low, "kPa", "menor pressão, nas abas que aliviam"),
                Sym("Md", worst.Md, "kN·m/m", "momento no vão, com a alma do U desprezada"), Sym("Mrd,simples", plain, "kN·m/m", "sem armadura em cima (24.5.2); zero com sismo ou fck acima de 40 MPa"),
                Sym("As,sup,a", Total("a"), "cm²", "barras de cima em a, na largura toda"), Sym("As,sup,b", Total("b"), "cm²", "barras de cima em b, na largura toda"))));
        var (v, rd) = (worst.High * Math.Max((span - flanges.Thickness - f.D) / 2, 0), SlabShear.VRd1(1, f.D, double.IsFinite(need) ? need : 0, concrete));
        checks.Add(new("CORTANTE_ENTRE_MESAS", "Força cortante entre as mesas do pilar em U", Norm with { Item = "19.4.1" }, worst.Load.Combination, 0, v / rd,
            Step("CORTANTE_ENTRE_MESAS", "Faixa de 1 m, a d/2 da face da mesa", "VSd ≤ VRd1", v / rd,
                Sym("VSd", v, "kN/m", "cortante da faixa"), Sym("VRd1", rd, "kN/m", "resistência sem armadura transversal"))));
        if (need > 0)
            notes.Add(new(CriteriaIssueKind.Note, "SAPATA_FACE_SUPERIOR", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"Entre as mesas do pilar em U a sapata traciona em cima (Md = {worst.Md:0.0} kN·m/m em {worst.Load.Combination}): arme a face de cima com {need * 1e4:0.00} cm²/m na direção de {dir}; sugira ou digite no Detalhamento \"{(dir == "a" ? CapBars.TopA : CapBars.TopB)}\" e grave."),
                Norm with { Item = "22.6.4.1.3" }));
    }
}
