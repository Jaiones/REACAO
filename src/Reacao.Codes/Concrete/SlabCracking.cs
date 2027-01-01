namespace Reacao.Codes.Concrete;

/// <summary>
/// Esforços de serviço num trecho da laje: área (m²) e momentos por metro (kN·m/m) nas direções das barras. Na nervura, o
/// comprimento no lugar da área e o momento da nervura em <paramref name="Mx"/>.
/// </summary>
public readonly record struct SlabPatch(double Area, double Mx, double My = 0, double Mxy = 0)
{
    /// <summary>Rigidez própria do trecho, no lugar da comum da laje: a região maciça da nervurada tem outra seção. Com ela, a
    /// área vem multiplicada pela razão entre a inércia por metro da seção comum e a do trecho, que é o peso dele na energia.</summary>
    public Func<double, bool, double>? Stiffness { get; init; }
}

/// <summary>
/// Efeito da fissuração na flecha da laje, trecho a trecho. Cada trecho tem a rigidez equivalente de Branson do momento dele
/// (ABNT NBR 6118:2023, 17.3.2.1.1), em cada direção, e a flecha elástica cresce na razão das energias de flexão: pelo
/// trabalho virtual, δ/δel = ∫ m·C·m dA / ∫ m·Cel·m dA, com C a flexibilidade do trecho e m os momentos do cálculo (a carga
/// real como virtual). Na torção vale a média geométrica das duas direções.
/// shortcut: os momentos não se redistribuem com a fissuração, o que aumenta a flecha (placa apoiada em quatro lados: de 6 %
/// a 30 % sobre a conta com iteração); iterar a rigidez na malha se a diferença governar.
/// </summary>
public static class SlabCracking
{
    /// <param name="patches">Trechos da laje na combinação.</param>
    /// <param name="stiffness">(EI)eq/(Ecs·Ic), de 0 a 1, para o momento (com sinal; positivo traciona embaixo) e a direção (verdadeiro = x).</param>
    /// <param name="poisson">Coeficiente de Poisson da análise.</param>
    /// <param name="critical">0 = trecho a trecho; 1 = a rigidez da seção mais fissurada do vão (momento positivo) na laje
    /// inteira; −1 = a do apoio (momento negativo), para o balanço.</param>
    /// <returns>Fator da flecha elástica, 1 ou mais.</returns>
    public static double Factor(IEnumerable<SlabPatch> patches, Func<double, bool, double> stiffness, double poisson, int critical = 0)
    {
        var (elastic, cracked, worst) = (0.0, 0.0, 1.0);
        foreach (var p in patches)
        {
            var own = p.Stiffness ?? stiffness;
            var (rx, ry) = (p.Mx == 0 ? 1 : own(p.Mx, true), p.My == 0 ? 1 : own(p.My, false));
            if (!(rx > 0 && ry > 0))
                throw new ArgumentException("A rigidez equivalente do trecho deve ser maior que zero.");
            var mean = Math.Sqrt(rx * ry);
            double Energy(double x, double y, double xy) =>
                p.Area * (p.Mx * p.Mx / x + p.My * p.My / y + (2 * (1 + poisson) * p.Mxy * p.Mxy - 2 * poisson * p.Mx * p.My) / xy);
            elastic += Energy(1, 1, 1);
            cracked += Energy(rx, ry, mean);
            worst = Math.Max(worst, 1 / Math.Min(p.Mx * critical > 0 ? rx : 1, p.My * critical > 0 ? ry : 1));
        }

        return critical != 0 ? worst : elastic > 0 ? Math.Max(cracked / elastic, 1) : 1;
    }

    /// <summary>
    /// Nervuras de uma direção: pelo trabalho virtual com a carga unitária no meio do vão, δ/δel = ∫ M·m/r dx / ∫ M·m dx, com m o
    /// triângulo da viga biapoiada (vale também na nervura contínua, teorema da redução) e r a rigidez relativa da seção. Conta
    /// nervura a nervura e devolve o da que mais desce: a energia da laje inteira misturava as nervuras de borda, pouco
    /// carregadas, e dava de 8 a 13 % a menos que a integração.
    /// </summary>
    /// <param name="ribs">Estações de cada nervura: posição ao longo do vão (m) e momento (positivo traciona embaixo).</param>
    /// <param name="stiffness">(EI)eq/(Ecs·Ic), de 0 a 1, para o momento.</param>
    public static double RibFactor(IEnumerable<IReadOnlyList<(double X, double M)>> ribs, Func<double, double> stiffness)
    {
        var (worst, factor) = (0.0, 1.0);
        foreach (var rib in ribs.Where(r => r.Count > 1))
        {
            var (start, span) = (rib[0].X, rib[^1].X - rib[0].X);
            var (elastic, cracked) = (0.0, 0.0);
            foreach (var (a, b) in rib.Zip(rib.Skip(1)))
            {
                var (m, at) = ((a.M + b.M) / 2, (a.X + b.X) / 2 - start);
                var work = (b.X - a.X) * m * Math.Min(at, span - at) / 2;
                (elastic, cracked) = (elastic + work, cracked + (m == 0 ? 0 : work / stiffness(m)));
            }

            if (Math.Abs(cracked) > worst && elastic != 0)
                (worst, factor) = (Math.Abs(cracked), Math.Max(cracked / elastic, 1));
        }

        return factor;
    }
}
