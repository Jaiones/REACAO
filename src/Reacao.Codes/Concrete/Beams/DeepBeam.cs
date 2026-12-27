using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Concrete.Beams;

/// <summary>
/// Viga-parede biapoiada pelo método das bielas e tirantes (NBR 6118:2023, 22.3 e 22.4.3): as cargas de cada metade
/// descem até o apoio por uma biela inclinada que fecha num banzo comprimido no alto e num tirante embaixo.
/// </summary>
/// <param name="EffectiveHeight">Altura considerada, m: a altura da viga, sem passar do vão.</param>
/// <param name="TieZone">u = 0,15·h, faixa da armadura de flexão distribuída (22.4.4.1), m.</param>
/// <param name="Lever">a = Md/R, da reação ao ponto de aplicação da resultante da metade (ℓ/4 na carga uniforme), m.</param>
/// <param name="Compression">y, altura do banzo comprimido com fcd1, m; infinito quando o banzo não cabe na altura.</param>
/// <param name="Arm">z entre o tirante e o banzo, m, com tg θ no máximo 2 (22.3.1) e até 0,15·h·(3 + ℓ/h) com ℓ/h &lt; 2 (CEB).</param>
/// <param name="Tie">Força no tirante FSd = Md/z, kN.</param>
/// <param name="As">As = FSd/fyd (22.3.3), m².</param>
/// <param name="NodeStress">Tensão vertical no apoio R/(b·c), kPa, contra fcd3 (nó CCT, 22.3.2 e 22.4.3).</param>
/// <param name="StrutStress">Tensão na biela junto ao apoio, (R/sen θ)/(b·(c·sen θ + u·cos θ)), kPa, contra fcd3.</param>
public sealed record DeepBeamResult(double EffectiveHeight, double TieZone, double Lever, double Compression, double Arm,
    double TanTheta, double Tie, double As, double NodeStress, double StrutStress, double Fcd1, double Fcd3)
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
    /// Com ℓ/h &lt; 2, z também não passa do braço recomendado pelo CEB, 0,15·h·(3 + ℓ/h) ou 0,6·ℓ com ℓ ≤ h (Araújo, Curso de
    /// Concreto Armado, 3. ed., 2010, v. 4, p. 102): o banzo comprimido não sobe até a face de cima como na viga esbelta.
    /// shortcut: carga no alto (22.4.1, Figura 22.2); carga pendurada embaixo pede a armadura de suspensão de 22.4.4.3.
    /// </summary>
    /// <param name="span">Vão ℓ, m.</param>
    /// <param name="h">Altura da viga, m.</param>
    /// <param name="b">Espessura, m.</param>
    /// <param name="md">Maior momento de cálculo no vão, kN·m.</param>
    /// <param name="reaction">Reação de cálculo no apoio que governa, kN.</param>
    /// <param name="support">Largura do apoio na direção do vão, m.</param>
    public static DeepBeamResult SimplySupported(double span, double h, double b, double md, double reaction, double support,
        ConcreteDesignParameters concrete, double fyk = 500_000)
    {
        if (!(span > 0 && h > 0 && b > 0 && support > 0 && reaction > 0))
            throw new ArgumentException("Vão, altura, espessura, apoio e reação precisam ser positivos.");
        var he = Math.Min(h, span);
        var u = 0.15 * he;
        var d = he - u / 2;
        md = Math.Abs(md);
        var a = md / reaction;
        var fcd1 = StrutAndTie.StrutStrength(StrutNode.Ccc, concrete);
        var fcd3 = StrutAndTie.StrutStrength(StrutNode.Cct, concrete);
        var disc = d * d - 2 * md / (b * fcd1);
        var y = disc >= 0 ? d - Math.Sqrt(disc) : double.PositiveInfinity;
        var z = double.IsFinite(y) ? Math.Min(d - y / 2, 2 * a) : 0;
        if (span < 2 * he) z = Math.Min(z, 0.15 * he * (3 + span / he));
        var tan = a > 0 ? z / a : 2;
        var tie = z > 0 ? md / z : double.PositiveInfinity;
        var theta = Math.Atan(tan);
        var node = reaction / (b * support);
        var strut = reaction / Math.Sin(theta) / (b * (support * Math.Sin(theta) + u * Math.Cos(theta)));
        return new DeepBeamResult(he, u, a, y, z, tan, tie, StrutAndTie.TieSteel(tie, fyk), node, strut, fcd1, fcd3);
    }

    /// <summary>Armadura mínima horizontal e vertical em malha: 0,075 % de b por face, por metro (22.4.4.1 e 22.4.4.3), m²/m.</summary>
    public static double MeshMinimumPerFace(double b) => 0.00075 * b;
}
