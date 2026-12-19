namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Tipo de nó ou biela para a resistência de cálculo à compressão (22.3.2).</summary>
public enum StrutNode
{
    /// <summary>Bielas prismáticas ou nós CCC: fcd1 = 0,85·αv2·fcd.</summary>
    Ccc,

    /// <summary>Bielas atravessadas por mais de um tirante, ou nós CTT ou TTT: fcd2 = 0,60·αv2·fcd.</summary>
    Ctt,

    /// <summary>Bielas atravessadas por tirante único, ou nós CCT: fcd3 = 0,72·αv2·fcd.</summary>
    Cct,
}

/// <summary>Parâmetros do modelo de bielas e tirantes da ABNT NBR 6118:2023 (22.3). Tensões em kN/m².</summary>
public static class StrutAndTie
{
    /// <summary>fcd1, fcd2 ou fcd3 com αv2 = 1 − fck/250 (22.3.2).</summary>
    public static double StrutStrength(StrutNode node, ConcreteDesignParameters concrete) =>
        node switch { StrutNode.Ccc => 0.85, StrutNode.Ctt => 0.60, _ => 0.72 } * (1 - concrete.FckMPa / 250) * concrete.Fcd;

    /// <summary>Tangente da biela inclinada entre 0,57 e 2 em relação ao tirante (22.3.1).</summary>
    public static bool StrutAngleOk(double tanTheta) => tanTheta >= 0.57 - 1e-12 && tanTheta <= 2 + 1e-12;

    /// <summary>As = FSd/fyd (22.3.3).</summary>
    public static double TieSteel(double force, double fyk = 500_000, DesignSituation situation = DesignSituation.Normal) =>
        Math.Abs(force) / Nbr6118.Fyd(fyk, situation);
}
