namespace Reacao.Codes.Concrete;

/// <summary>Posição do pilar em planta, para o coeficiente de correção do pré-dimensionamento.</summary>
public enum ColumnPosition
{
    /// <summary>Pilar intermediário (interno).</summary>
    Interior,

    /// <summary>Pilar de extremidade (borda).</summary>
    Edge,

    /// <summary>Pilar de canto.</summary>
    Corner,
}

/// <summary>
/// Pré-dimensionamento de vigas, pilares e lajes maciças de edifício, para lançar a estrutura antes do cálculo: é só o
/// ponto de partida, e quem confere é a verificação depois da análise. Vigas e pilares por Pelizaro e Cunha, "Estudo do
/// pré-dimensionamento de lajes, vigas e pilares de concreto", Horizonte Científico (UFU), 2017 (Tabelas 10 e 15, Eq. 2
/// e 3); largura da viga por Cunha, Estruturas de concreto armado (apostila UFU, 2014), citada por Araújo (TCC UFC,
/// 2018, p. 39); laje por Pinheiro, Muzardo e Santos (2003), citados por Araújo (2018, Eq. 4 e 6). Mínimos da NBR
/// 6118:2023, 13.2.2 a 13.2.4.1. Unidades: m, kN, kN/m² e fck em MPa. Medidas arredondadas para cima (5 cm em vigas e
/// pilares, 1 cm em lajes).
/// </summary>
public static class PreDesign
{
    /// <summary>Menor altura de viga do pré-dimensionamento, m (prática de projeto; ver <see cref="Beam"/>).</summary>
    public const double MinBeamHeight = 0.25;

    /// <summary>
    /// Viga: h = 10,5 % a 13,5 % do vão (Tabela 15: central ou periférica, apoiando outras vigas ou não). Largura
    /// pedida (a espessura da parede) ou, sem ela, 12 cm até 4 m de vão, 20 cm até 8 m e 25 cm acima; nunca abaixo de
    /// 12 cm (13.2.2). Altura nunca abaixo de 25 cm: a NBR 6118 não fixa altura mínima de viga, e o vão curto daria
    /// uma viga baixa demais para os estribos e as duas camadas de barras (o h de 5 cm de uma viga curta de IFC derrubava a
    /// verificação). shortcut: 25 cm é prática de projeto, não item de norma; trocar se o João der outra referência.
    /// shortcut: sem balanço (a fonte não trata); para balanço passe o dobro do comprimento como vão.
    /// </summary>
    public static (double B, double H) Beam(double span, bool peripheral, bool carriesBeams, double? width = null)
    {
        if (!(span > 0)) throw new ArgumentOutOfRangeException(nameof(span), "O vão precisa ser maior que zero.");
        var ratio = (peripheral, carriesBeams) switch
        {
            (false, true) => 0.135,
            (false, false) => 0.115,
            (true, true) => 0.115,
            (true, false) => 0.105,
        };
        var b = Math.Max(width ?? (span <= 4 ? 0.12 : span <= 8 ? 0.20 : 0.25), 0.12);
        return (b, Math.Max(Up(ratio * span, 0.05), MinBeamHeight));
    }

    /// <summary>
    /// Pilar: Nd = 1,4·Ai·[qT·(np + 0,7) + qc] (Eq. 3), σid = 0,85·fcd + ρ·(fsd − 0,85·fcd) com ρ = 2 % e fsd = 420 MPa
    /// (Eq. 2) e Ac = γcorr·Nd/σid, com γcorr 1,4 (intermediário), 2,2 (extremidade) e 3,4 (canto) da Tabela 10.
    /// qT padrão 12 kN/m² (paredes de tijolo cerâmico) e qc 1,5 kN/m² (telha de concreto ou cerâmica em madeira), os
    /// valores da fonte. Lado mínimo 19 cm e área mínima 360 cm² (13.2.3); com <paramref name="width"/>, o outro lado
    /// cresce até a área.
    /// </summary>
    public static (double B, double H) Column(double influenceArea, int floorsAbove, double fck, ColumnPosition position,
        double floorLoad = 12, double roofLoad = 1.5, double? width = null)
    {
        var area = Math.Max(ColumnArea(influenceArea, floorsAbove, fck, position, floorLoad, roofLoad), 0.036);
        var b = Math.Max(width ?? Up(Math.Sqrt(area), 0.05), 0.19);
        return (b, Math.Max(b, Up(area / b, 0.05)));
    }

    /// <summary>Área de concreto do pilar pela carga (m²), γ·Nd/σid, antes do mínimo de 360 cm² e do arredondamento de <see cref="Column"/>.</summary>
    public static double ColumnArea(double influenceArea, int floorsAbove, double fck, ColumnPosition position, double floorLoad = 12, double roofLoad = 1.5)
    {
        if (!(influenceArea > 0) || floorsAbove < 0 || !(fck > 0))
            throw new ArgumentException("Exige área de influência e fck maiores que zero e pavimentos acima não negativos.");
        var nd = 1.4 * influenceArea * (floorLoad * (floorsAbove + 0.7) + roofLoad);
        var fcd = 0.85 * fck * 1000 / 1.4;
        var sigma = fcd + 0.02 * (420_000 - fcd);
        var gamma = position switch { ColumnPosition.Corner => 3.4, ColumnPosition.Edge => 2.2, _ => 1.4 };
        return gamma * nd / sigma;
    }

    /// <summary>
    /// Laje maciça: d = (2,5 − 0,1·n)·ℓ*/100, com ℓ* = mín(ℓx; 0,7·ℓy) e n bordas engastadas, e h = d + 3 cm; mínimo
    /// de 13.2.4.1 (7 cm de cobertura, 8 cm de piso e 10 cm em balanço).
    /// </summary>
    public static double Slab(double lx, double ly, int fixedEdges, bool roof = false, bool cantilever = false)
    {
        if (!(lx > 0 && ly > 0) || fixedEdges is < 0 or > 4)
            throw new ArgumentException("Exige vãos maiores que zero e de 0 a 4 bordas engastadas.");
        var (small, large) = (Math.Min(lx, ly), Math.Max(lx, ly));
        var d = (2.5 - 0.1 * fixedEdges) * Math.Min(small, 0.7 * large) / 100;
        return Math.Max(Up(d + 0.03, 0.01), cantilever ? 0.10 : roof ? 0.07 : 0.08);
    }

    private static double Up(double value, double step) => Math.Round(Math.Ceiling(value / step - 1e-9) * step, 4);
}
