using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Concrete.Beams;

/// <summary>
/// Viga-parede pelo método das bielas e tirantes (NBR 6118:2023, 22.3 e 22.4.3): as cargas de cada metade do vão descem até
/// o apoio por uma biela inclinada que fecha num banzo comprimido no alto e num tirante embaixo; sobre o apoio em que a viga
/// continua, um tirante no alto equilibra o momento negativo.
/// </summary>
/// <param name="EffectiveHeight">Altura considerada, m: a altura da viga, sem passar do vão.</param>
/// <param name="TieZone">u = 0,15·h, faixa da armadura de flexão distribuída (22.4.4.1), m.</param>
/// <param name="Lever">a = (Md + |Md−|)/R, da reação ao ponto de aplicação da resultante da metade (ℓ/4 na carga uniforme), m.</param>
/// <param name="Compression">y, altura do banzo comprimido com fcd1, m; infinito quando o banzo não cabe na altura.</param>
/// <param name="Arm">z entre o tirante e o banzo, m, com tg θ no máximo 2 (22.3.1) e até o braço do CEB (<see cref="DeepBeam.ArmLimit"/>).</param>
/// <param name="Tie">Força no tirante FSd = Md/z, kN.</param>
/// <param name="As">As = FSd/fyd (22.3.3), m².</param>
/// <param name="TopAs">Tirante do momento negativo no apoio, |Md−|/(z·fyd), m².</param>
/// <param name="NodeStress">Tensão vertical no apoio R/(b·c), kPa, contra fcd3 (nó CCT, 22.3.2 e 22.4.3).</param>
/// <param name="StrutStress">Tensão na biela junto ao apoio, (R/sen θ)/(b·(c·sen θ + u·cos θ)), kPa, contra fcd3.</param>
public sealed record DeepBeamResult(double EffectiveHeight, double TieZone, double Lever, double Compression, double Arm,
    double TanTheta, double Tie, double As, double TopAs, double NodeStress, double StrutStress, double Fcd1, double Fcd3)
{
    /// <summary>Banzo cabe, biela entre 0,57 e 2 e tensões no apoio até fcd3.</summary>
    public bool Ok => double.IsFinite(Compression) && TanTheta >= 0.57 - 1e-12 && NodeStress <= Fcd3 + 1e-9 && StrutStress <= Fcd3 + 1e-9;
}

public static class DeepBeam
{
    /// <summary>
    /// Banzo comprimido de altura y com fcd1 no alto: Md = b·y·fcd1·(d − y/2), d = h − u/2, então
    /// y = d − √(d² − 2·Md/(b·fcd1)) e z = d − y/2 (Silva, Vigas-parede, monografia de especialização UFMG, 2024, seção
    /// 6.1.2, Eq. 1, modelo da Fig. 44a). Com tg θ = z/a acima de 2 vale z = 2a, o limite de 22.3.1 (tirante maior).
    /// z também não passa de <see cref="ArmLimit"/>: o banzo comprimido não sobe até a face de cima como na viga esbelta.
    /// shortcut: carga no alto (22.4.1, Figura 22.2); carga pendurada embaixo pede a armadura de suspensão de 22.4.4.3.
    /// </summary>
    /// <param name="span">Vão ℓ, m.</param>
    /// <param name="h">Altura da viga, m.</param>
    /// <param name="b">Espessura, m.</param>
    /// <param name="md">Maior momento positivo de cálculo no vão, kN·m.</param>
    /// <param name="reaction">Reação de cálculo no apoio, só a deste vão, kN.</param>
    /// <param name="support">Largura do apoio na direção do vão, m; no apoio interno, a que fica do lado deste vão.</param>
    /// <param name="negative">Momento negativo de cálculo neste apoio, em módulo, kN·m.</param>
    /// <param name="continuousEnds">Pontas do vão em que a viga continua: 0, 1 ou 2.</param>
    public static DeepBeamResult Design(double span, double h, double b, double md, double reaction, double support,
        ConcreteDesignParameters concrete, double negative = 0, int continuousEnds = 0, double fyk = 500_000)
    {
        if (!(span > 0 && h > 0 && b > 0 && support > 0 && reaction > 0))
            throw new ArgumentException("Vão, altura, espessura, apoio e reação precisam ser positivos.");
        var he = Math.Min(h, span);
        var u = 0.15 * he;
        var d = he - u / 2;
        (md, negative) = (Math.Abs(md), Math.Abs(negative));
        var a = (md + negative) / reaction;
        var fcd1 = StrutAndTie.StrutStrength(StrutNode.Ccc, concrete);
        var fcd3 = StrutAndTie.StrutStrength(StrutNode.Cct, concrete);
        var disc = d * d - 2 * Math.Max(md, negative) / (b * fcd1);
        var y = disc >= 0 ? d - Math.Sqrt(disc) : double.PositiveInfinity;
        var z = double.IsFinite(y) ? Math.Min(Math.Min(d - y / 2, 2 * a), ArmLimit(span, he, continuousEnds)) : 0;
        var tan = a > 0 ? z / a : 2;
        double Tie(double m) => m <= 0 ? 0 : z > 0 ? m / z : double.PositiveInfinity;
        var theta = Math.Atan(tan);
        var node = reaction / (b * support);
        var strut = reaction / Math.Sin(theta) / (b * (support * Math.Sin(theta) + u * Math.Cos(theta)));
        return new DeepBeamResult(he, u, a, y, z, tan, Tie(md), StrutAndTie.TieSteel(Tie(md), fyk), StrutAndTie.TieSteel(Tie(negative), fyk), node, strut, fcd1, fcd3);
    }

    /// <summary>
    /// Braço de alavanca recomendado pelo CEB (Araújo, Curso de Concreto Armado, 3. ed., 2010, v. 4, p. 102 e 103), com ℓ/h até 1 no
    /// limite da altura considerada: biapoiada, 0,15·h·(3 + ℓ/h); vão com continuidade numa ponta só, 0,10·h·(2,5 + 2·ℓ/h);
    /// nas duas, 0,15·h·(2 + ℓ/h). Araújo dá a segunda até ℓ/h = 2,5; daí até 3 fica no valor de 2,5, que é 0,75·h.
    /// </summary>
    public static double ArmLimit(double span, double effectiveHeight, int continuousEnds)
    {
        var (h, r) = (effectiveHeight, span / effectiveHeight);
        return continuousEnds switch
        {
            0 => r < 2 ? 0.15 * h * (3 + r) : double.PositiveInfinity,
            1 => Math.Min(0.10 * h * (2.5 + 2 * r), 0.75 * h),
            _ => Math.Min(0.15 * h * (2 + r), 0.75 * h),
        };
    }

    /// <summary>
    /// Parte do momento negativo de viga esbelta que sobra no apoio interno com a deformação por cortante: 1/(1 + 0,72·(h/ℓ)²), da
    /// viga de Timoshenko engastada numa ponta e apoiada na outra, com carga simétrica, seção retangular (κ = 5/6) e ν = 0,2.
    /// Araújo (v. 4, p. 100) registra o efeito, positivo maior e negativo menor, sem número. Com continuidade nas duas
    /// pontas a perda é menor: a favor da segurança no positivo.
    /// </summary>
    public static double NegativeKept(double span, double h) => 1 / (1 + 0.72 * Math.Pow(Math.Min(h, span) / span, 2));

    /// <summary>
    /// Parte do negativo da análise que dimensiona o apoio interno: inteira até ℓ/h = 1,25, <see cref="NegativeKept"/> a partir de 1,75 e
    /// linear no meio. 22.4.3 pede as forças dos tirantes perto das do modelo plano elástico: com este fator o tirante do apoio ainda
    /// fica de 1,08 a 4,3 vezes o do estado plano de tensões (ℓ/h de 1,4 a 2,9, apoios de 0,05 a 0,20·ℓ, carga uniforme ou no meio).
    /// Abaixo de 1,25 não sobra folga, porque o braço elástico encolhe mais que o do CEB.
    /// </summary>
    public static double NegativeDesign(double span, double h) =>
        1 - Math.Clamp((span / Math.Min(h, span) - 1.25) / 0.5, 0, 1) * (1 - NegativeKept(span, h));

    /// <summary>
    /// Armadura negativa por faixa da altura h, sem passar do vão (22.4.4.1): (ℓ/2h − 0,5) de As nos 20 % de cima e o resto nos 60 %
    /// do meio; com ℓ ≤ h, tudo no meio.
    /// </summary>
    public static double TopShare(double span, double h) => Math.Clamp(span / Math.Min(h, span) / 2 - 0.5, 0, 1);

    /// <summary>Armadura mínima horizontal e vertical em malha: 0,075 % de b por face, por metro (22.4.4.1 e 22.4.4.3), m²/m.</summary>
    public static double MeshMinimumPerFace(double b) => 0.00075 * b;
}
