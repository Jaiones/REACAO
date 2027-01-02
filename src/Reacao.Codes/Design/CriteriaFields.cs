using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>Tipo do valor de um campo de critério.</summary>
public enum CriteriaFieldKind
{
    /// <summary>Número, na unidade do campo; nulo quando o campo admite "automático".</summary>
    Number,

    /// <summary>Sim ou não.</summary>
    Boolean,

    /// <summary>Um dos textos de <see cref="CriteriaField.Choices"/>.</summary>
    Choice,
}

/// <summary>
/// Um campo do critério de projeto de um tipo de barra (roteiro 4.2b, proposta em
/// <c>docs/interface/criterios-por-tipo.md</c>). A chave é estável e aponta para a propriedade de
/// <see cref="MemberDesign"/> que o campo preenche; a tela mostra rótulo, unidade, padrão e ajuda.
/// </summary>
/// <param name="Key">Chave estável, por exemplo <c>deflection.total.ratio</c> (ver <see cref="CriteriaKeys"/>).</param>
/// <param name="Label">Rótulo curto (PT-BR e EN-US).</param>
/// <param name="Kind">Tipo do valor.</param>
/// <param name="Unit">Unidade; vazia quando adimensional.</param>
/// <param name="Default">Padrão do tipo de barra; nulo = sem valor ("automático" ou "não verifica").</param>
/// <param name="Help">Ajuda do botão "?", com o item da norma.</param>
public sealed record CriteriaField(string Key, HelpText Label, CriteriaFieldKind Kind, string Unit, object? Default, HelpText Help)
{
    /// <summary>Menor valor aceito, exclusivo, para campos numéricos (todos os de hoje pedem valor maior que zero).</summary>
    public double ExclusiveMinimum => 0.0;

    /// <summary>Valores aceitos no tipo <see cref="CriteriaFieldKind.Choice"/>.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];
}

/// <summary>Chaves dos campos de critério, iguais às propriedades de <see cref="MemberDesign"/>.</summary>
public static class CriteriaKeys
{
    /// <summary><see cref="MemberDesign.BucklingY"/>, coeficiente K.</summary>
    public const string BucklingY = "buckling.y.factor";

    /// <summary><see cref="MemberDesign.BucklingZ"/>, coeficiente K.</summary>
    public const string BucklingZ = "buckling.z.factor";

    /// <summary><see cref="MemberDesign.SkipBuckling"/>.</summary>
    public const string SkipBuckling = "skipBuckling";

    /// <summary><see cref="LateralBuckling.Cb"/>.</summary>
    public const string Cb = "lateralBuckling.cb";

    /// <summary><see cref="DeflectionLimits.Total"/>, denominador de L/n.</summary>
    public const string DeflectionTotal = "deflection.total.ratio";

    /// <summary><see cref="DeflectionLimits.Active"/>, denominador de L/n.</summary>
    public const string DeflectionActive = "deflection.active.ratio";

    /// <summary><see cref="MemberDesign.Pretensioned"/>.</summary>
    public const string Pretensioned = "pretensioned";

    /// <summary><see cref="MemberDesign.CheckOnly"/>.</summary>
    public const string CheckOnly = "checkOnly";
}

/// <summary>Limites de esbeltez do responsável técnico no lugar dos recomendados (NBR 8800:2024, 5.2.8.3 e 5.3.7.2), nas opções do critério.</summary>
public static class SlendernessKeys
{
    /// <summary>Limite de L/r da barra tracionada; vazio = 300.</summary>
    public const string Tension = "slenderness.tension";

    /// <summary>Limite de L/r da barra comprimida; vazio = 200.</summary>
    public const string Compression = "slenderness.compression";
}

/// <summary>Chaves das opções do critério só para formados a frio (NBR 14762), fora dos campos de <see cref="MemberDesign"/>.</summary>
public static class ColdFormedKeys
{
    /// <summary>Comprimento de apoio c da terça sobre a mesa (m), para a força concentrada do Anexo D; vazio = apoio pela alma.</summary>
    public const string BearingLength = "coldFormed.bearingLength";

    /// <summary>Telha de aço parafusada na mesa de cima (tracionada na sucção): M_Rd do Anexo F para a mesa de baixo comprimida.</summary>
    public const string PanelOnTensionFlange = "coldFormed.panelOnTensionFlange";
}

/// <summary>Torção da barra de seção aberta monossimétrica (U, U enrijecido, cartola).</summary>
public static class TorsionKeys
{
    /// <summary>Barra travada contra o giro (laje, telha, travamentos): a carga no vão fora do centro de torção não gira a seção.</summary>
    public const string Restrained = "torsion.restrained";
}

/// <summary>Área líquida da tração quando a ligação não está no modelo (5.2.4 e 5.2.5): o usuário informa pela ligação que vai usar.</summary>
public static class TensionKeys
{
    /// <summary>A_n/A_g da pior ponta (de 0 a 1): furos da ligação descontados.</summary>
    public const string NetRatio = "tension.netRatio";

    /// <summary>C_t da pior ponta (de 0 a 1), pela 5.2.5; 1 quando todos os elementos da seção estão ligados.</summary>
    public const string Ct = "tension.ct";
}

/// <summary>
/// Campos de critério de cada norma de aço por tipo de barra (roteiro 4.2b). Só o contrato e os padrões: guardar os
/// critérios no arquivo é da frente Formato (formato 14), e a herança barra → critério é do editor. Os padrões de
/// flecha são os da NBR 8800:2024, Anexo B, Tabela B.1 (viga de piso L/350, terça L/250; conferidos com o texto da norma em 25/12/2026); a NBR 14762 remete a eles.
/// Comprimentos e travamentos de cada barra (Lb, posições) não entram: dependem da barra, não do tipo.
/// </summary>
public static class CriteriaFields
{
    /// <summary>Campos do critério para a norma e o tipo de barra, na ordem da tela.</summary>
    public static IReadOnlyList<CriteriaField> For(SteelDesignCode code, MemberRole role)
    {
        var norm = code == SteelDesignCode.Nbr8800 ? Nbr8800.Ref("5.3") : new NormReference("ABNT NBR 14762", "2010", "9.7");
        var annexB = Nbr8800.Ref("Anexo B", "Tabela B.1");
        CriteriaField Buckling(string key, string axis) => new(
            key,
            new($"Flambagem em {axis}: K", $"Buckling about {axis}: K", null),
            CriteriaFieldKind.Number,
            string.Empty,
            1.0,
            code == SteelDesignCode.Nbr8800
                ? new($"Fator sobre o comprimento da barra para o comprimento de flambagem em {axis}. A NBR 8800:2024 trabalha com o comprimento destravado; use 1 quando a barra é travada só nas pontas.",
                    $"Factor on the member length giving the buckling length about {axis}. NBR 8800:2024 works with the unbraced length; use 1 when the member is braced only at its ends.", norm)
                : new($"Coeficiente de flambagem K em {axis}: o comprimento efetivo é K·L.",
                    $"Effective length factor K about {axis}: the effective length is K·L.", norm));
        var skip = new CriteriaField(
            CriteriaKeys.SkipBuckling,
            new("Não verificar flambagem", "Do not check buckling", null),
            CriteriaFieldKind.Boolean,
            string.Empty,
            false,
            new("Desliga a flambagem por compressão; o resto das verificações continua.",
                "Turns off compression buckling; the other checks still run.", null));
        var cb = new CriteriaField(
            CriteriaKeys.Cb,
            new("Cb", "Cb", null),
            CriteriaFieldKind.Number,
            string.Empty,
            null,
            new("Fator de momento não uniforme da flambagem lateral com torção. Vazio: calculado pela norma com o diagrama de momentos.",
                "Lateral-torsional buckling modification factor. Empty: computed from the moment diagram as the code prescribes.",
                code == SteelDesignCode.Nbr8800 ? Nbr8800.Ref("5.4.2.3") : new NormReference("ABNT NBR 14762", "2010", "9.8.2.2")));
        CriteriaField Deflection(string key, double? ratio, bool active) => new(
            key,
            active ? new("Flecha ativa: L/", "Active deflection: L/", null) : new("Flecha total: L/", "Total deflection: L/", null),
            CriteriaFieldKind.Number,
            string.Empty,
            ratio,
            new(active
                    ? "Denominador da flecha limite da parcela que ocorre depois da construção do elemento que pode ser danificado. Vazio: não verifica."
                    : "Denominador da flecha limite com todas as cargas da combinação de serviço. Vazio: não verifica.",
                active
                    ? "Denominator of the limit for the deflection that occurs after the vulnerable element is built. Empty: not checked."
                    : "Denominator of the limit for the total deflection in the serviceability combination. Empty: not checked.",
                annexB));
        var pretensioned = new CriteriaField(
            CriteriaKeys.Pretensioned,
            new("Montada com pré-tensão", "Pretensioned", null),
            CriteriaFieldKind.Boolean,
            string.Empty,
            false,
            new("Tirante de barra redonda esticado na montagem: fica fora do limite de esbeltez das barras tracionadas.",
                "Round-bar tie tensioned at erection: exempt from the tension slenderness limit.", Nbr8800.Ref("5.2.8.1")));
        var checkOnly = new CriteriaField(
            CriteriaKeys.CheckOnly,
            new("Só verificar", "Check only", null),
            CriteriaFieldKind.Boolean,
            string.Empty,
            false,
            new("Verifica o perfil sem trocá-lo por outro no dimensionamento.",
                "Checks the section without replacing it during design.", null));

        var annexL = Nbr8800.Ref("Anexo L");
        CriteriaField Mixed(string key, string pt, string en, string unit, object? value, string helpPt, string helpEn) =>
            new(key, new(pt, en, null), CriteriaFieldKind.Number, unit, value, new(helpPt, helpEn, annexL));
        CriteriaField Vib(string key, string pt, string en, string unit, object? value, string helpPt, string helpEn) =>
            new(key, new(pt, en, null), CriteriaFieldKind.Number, unit, value, new(helpPt, helpEn, Nbr8800.Ref("Anexo I")));
        CriteriaField Encased(string key, string pt, string en) =>
            new(key, new($"Pilar misto (I revestido): {pt} (mm)", $"Composite column (encased I): {en} (mm)", null), CriteriaFieldKind.Number, "mm", null,
                new("Perfil I totalmente revestido com concreto armado (Anexo M), com o f_ck acima; 4 barras CA-50 nos cantos.",
                    "Fully encased I section with reinforced concrete (Annex M), with the f_ck above; 4 CA-50 corner bars.", Nbr8800.Ref("Anexo M")));
        CriteriaField[] composite = code == SteelDesignCode.Nbr8800
            ?
            [
                Mixed(CompositeBeamKeys.SlabThickness, "Viga mista: espessura da laje t_c (m)", "Composite beam: slab thickness t_c (m)", "m", null,
                    "Vazio: viga de aço só. Na laje com fôrma de aço, a espessura acima da fôrma. O momento positivo passa a ser resistido pela seção mista.",
                    "Empty: steel beam only. With steel deck, the thickness above the deck. Positive moment is then resisted by the composite section."),
                Mixed(CompositeBeamKeys.Fck, "Viga mista: f_ck da laje (MPa)", "Composite beam: slab f_ck (MPa)", "MPa", 25.0,
                    "Resistência do concreto da laje; E_c é o secante da NBR 6118.", "Slab concrete strength; E_c is the NBR 6118 secant modulus."),
                Mixed(CompositeBeamKeys.SlabKind, "Viga mista: laje (1 maciça, 2 e 3 steel deck)", "Composite beam: slab (1 solid, 2 and 3 steel deck)", string.Empty, 1.0,
                    "1 maciça; 2 fôrma de aço com nervuras perpendiculares à viga; 3 paralelas.", "1 solid; 2 steel deck with ribs perpendicular to the beam; 3 parallel."),
                Mixed(CompositeBeamKeys.FormHeight, "Viga mista: altura da fôrma h_F (m)", "Composite beam: deck height h_F (m)", "m", null,
                    "Só com fôrma de aço.", "Steel deck only."),
                Mixed(CompositeBeamKeys.BeamSpacing, "Viga mista: distância às vigas vizinhas (m)", "Composite beam: spacing to adjacent beams (m)", "m", null,
                    "Largura efetiva: de cada lado, o menor entre L/8 e metade desta distância.", "Effective width: on each side, the lesser of L/8 and half this spacing."),
                Mixed(CompositeBeamKeys.StudCount, "Viga mista: conectores do apoio ao meio do vão (igualmente espaçados)", "Composite beam: studs from support to midspan (evenly spaced)", string.Empty, null,
                    "Conectores pino com cabeça entre o apoio e a seção de momento máximo.", "Headed studs between the support and the maximum moment section."),
                Mixed(CompositeBeamKeys.StudDiameter, "Viga mista: diâmetro do conector (m)", "Composite beam: stud diameter (m)", "m", 0.019,
                    "Diâmetro do fuste do conector.", "Stud shank diameter."),
                Mixed(CompositeBeamKeys.TransverseSteel, "Viga mista: armadura da laje transversal à viga (cm²/m)", "Composite beam: slab rebar across the beam (cm²/m)", "cm²/m", null,
                    "CA-50, barras de cima mais as de baixo que cruzam a viga, ancoradas dos dois lados. Vazio: a ficha diz quanto precisa.",
                    "CA-50, top plus bottom bars crossing the beam, anchored on both sides. Empty: the member sheet states the required area."),
                new(CompositeBeamKeys.Shored, new("Viga mista: escorada", "Composite beam: shored", null), CriteriaFieldKind.Boolean, string.Empty, false,
                    new("Construção escorada: muda o grau mínimo de interação.", "Shored construction: changes the minimum degree of interaction.", annexL)),
                new(CompositeBeamKeys.CamberFresh, new("Viga mista: contraflecha do concreto fresco", "Composite beam: camber for the fresh concrete", null), CriteriaFieldKind.Boolean, string.Empty, false,
                    new("Não escorada: o perfil sai de fábrica com a contraflecha que falta para o limite da flecha (ao milímetro), até a flecha do peso próprio e do concreto fresco no perfil sozinho.",
                        "Unshored: the section is cambered by what the total deflection exceeds the limit (to the millimetre), up to the self-weight and fresh-concrete deflection of the steel alone.", annexL)),
                Mixed(CompositeBeamKeys.ConstructionLoad, "Viga mista: sobrecarga de construção (kN/m²)", "Composite beam: construction load (kN/m²)", "kN/m²", 1.0,
                    "Não escorada: com a laje fresca, sobre o perfil sozinho na fase de construção. Confira com o plano de obra.", "Unshored: with the fresh slab, on the steel section alone during construction. Check against the erection plan."),
                Vib(VibrationKeys.FloorMass, "Vibração: massa do piso (kg/m²)", "Vibration: floor mass (kg/m²)", "kg/m²", null,
                    "Combinação frequente com ψ = 0,1 na sobrecarga. Vazio: sai das cargas verticais da viga nos casos permanentes e variáveis, divididas pela distância entre vigas.",
                    "Frequent combination with ψ = 0.1 on live load. Empty: taken from the beam's vertical loads in the permanent and variable cases, divided by the beam spacing."),
                Vib(VibrationKeys.FloorWidth, "Vibração: largura do piso n_p·L_p (m)", "Vibration: floor width n_p·L_p (m)", "m", null,
                    "Extensão do piso na direção das vigas principais; limita a largura colaborante.", "Floor extent along the main beams; caps the participating width."),
                Vib(VibrationKeys.Damping, "Vibração: amortecimento β", "Vibration: damping β", string.Empty, 0.02,
                    "Soma das parcelas da Tabela I.2 (estrutura 0,01 + uso).", "Sum of the Table I.2 parts (structure 0.01 + use)."),
                Vib(VibrationKeys.PeakLimit, "Vibração: aceleração-limite (m/s²)", "Vibration: peak acceleration limit (m/s²)", "m/s²", 0.05,
                    "Tabela I.3 pela ocupação: 0,05 escritórios e residências.", "Table I.3 by occupancy: 0.05 offices and homes."),
            ]
            : [];
        CriteriaField[] bearing = code == SteelDesignCode.Nbr14762
            ?
            [
                new(ColdFormedKeys.BearingLength, new("Apoio sobre a mesa: comprimento c (m)", "Bearing on the flange: length c (m)", null), CriteriaFieldKind.Number, "m", null,
                    new("Terça apoiada pela mesa: verifica a força concentrada na alma nas pontas (mínimo 20 mm). Vazio: apoio pela alma (cantoneira parafusada), sem a verificação.",
                        "Purlin bearing on its flange: checks the concentrated force on the web at the ends (20 mm minimum). Empty: web cleat support, not checked.",
                        new NormReference("ABNT NBR 14762", "2010", "Anexo D"))),
                new(ColdFormedKeys.PanelOnTensionFlange, new("Telha de aço parafusada na mesa de cima", "Steel sheeting screwed to the top flange", null), CriteriaFieldKind.Boolean, string.Empty, false,
                    new("Na sucção, com a mesa de baixo comprimida e livre, M_Rd = R·W_ef·f_y/γ (Anexo F) em vez da FLT; vale só com as condições de montagem do anexo (telha, parafusos, traspasse).",
                        "Under suction, with the bottom flange compressed and free, M_Rd = R·W_ef·f_y/γ (Annex F) instead of LTB; only with the annex's erection conditions (sheeting, screws, laps).",
                        new NormReference("ABNT NBR 14762", "2010", "Anexo F"))),
            ]
            : [];
        CriteriaField[] filled = code == SteelDesignCode.Nbr8800
            ?
            [
                new(CompositeColumnKeys.Fck, new("Pilar misto: f_ck do concreto (MPa)", "Composite column: concrete f_ck (MPa)", null), CriteriaFieldKind.Number, "MPa", null,
                    new("Tubo de aço preenchido sem armadura ou perfil I revestido (Anexo M, modelo de cálculo I). Vazio: perfil de aço só.",
                        "Concrete-filled steel tube without rebar or encased I section (Annex M, design model I). Empty: steel section only.", Nbr8800.Ref("Anexo M"))),
                Encased(CompositeColumnKeys.Width, "b_c do concreto, paralela às mesas", "b_c of the concrete, parallel to the flanges"),
                Encased(CompositeColumnKeys.Height, "h_c do concreto, paralela à alma", "h_c of the concrete, parallel to the web"),
                Encased(CompositeColumnKeys.BarDiameter, "diâmetro das 4 barras de canto", "diameter of the 4 corner bars"),
                Encased(CompositeColumnKeys.BarCover, "eixo das barras de canto à face", "corner bar axis to the face"),
            ]
            : [];
        CriteriaField[] runway = code == SteelDesignCode.Nbr8800
            ?
            [
                new(DeflectionKeys.HorizontalRatio, new("Flecha horizontal: n de L/n", "Horizontal deflection: n of L/n", null), CriteriaFieldKind.Number, string.Empty, null,
                    new("Viga de rolamento: separa a flecha em vertical (eixo local z, contra o limite total) e horizontal (eixo local y, contra L/n; 500 na Tabela B.1, 750 no regime severo), e o momento em y do perfil I fica só com a mesa superior (força transversal no topo do trilho). Vazio: só a flecha total.",
                        "Crane runway beam: splits the deflection into vertical (local z, against the total limit) and horizontal (local y, against L/n; 500 in Table B.1, 750 for severe service). Empty: total deflection only.", Nbr8800.Ref("Anexo B", "Tabela B.1"))),
                new(FatigueKeys.Category, new("Fadiga: categoria do detalhe", "Fatigue: detail category", null), CriteriaFieldKind.Choice, string.Empty, null,
                    new("Viga de ponte rolante ou apoio de máquina: categoria do metal-base no detalhe mais desfavorável (Tabela H.1). Vazio: fadiga não verificada.",
                        "Crane runway or machine support: base metal category at the worst detail (Table H.1). Empty: fatigue not checked.", Nbr8800.Ref("Anexo H", "Tabela H.1")))
                    { Choices = ["A", "B", "B'", "C", "D", "E", "E'"] },
                new(FatigueKeys.Cycles, new("Fadiga: ciclos na vida útil N", "Fatigue: cycles in the service life N", null), CriteriaFieldKind.Number, string.Empty, null,
                    new("Número de ciclos de variação de tensões, pela operação da ponte. Entram as posições da ponte que carregam a barra.",
                        "Number of stress cycles, from the crane operation. The crane positions that load the member are used.", Nbr8800.Ref("Anexo H"))),
            ]
            : [];
        // Os limites de esbeltez da NBR 8800 são recomendações: 5.2.8.3 e 5.3.7.2 deixam outro limite ao responsável técnico.
        CriteriaField Slender(string key, string pt, string en, double value, string item) => new(key, new(pt, en, null), CriteriaFieldKind.Number, string.Empty, null,
            new($"Limite de L/r que o responsável técnico adota no lugar do recomendado ({value:0}). Vazio: {value:0}.",
                $"L/r limit adopted by the engineer of record instead of the recommended one ({value:0}). Empty: {value:0}.", Nbr8800.Ref(item)));
        CriteriaField[] slender = code == SteelDesignCode.Nbr8800
            ? [Slender(SlendernessKeys.Tension, "Esbeltez da barra tracionada: limite de L/r", "Tension member slenderness: L/r limit", 300, "5.2.8.3"),
                Slender(SlendernessKeys.Compression, "Esbeltez da barra comprimida: limite de L/r", "Compression member slenderness: L/r limit", 200, "5.3.7.2")]
            : [];
        var tensionRef = code == SteelDesignCode.Nbr8800 ? Nbr8800.Ref("5.2.5") : new NormReference("ABNT NBR 14762", "2010", "9.6");
        CriteriaField[] net =
        [
            new(TensionKeys.NetRatio, new("Tração: A_n/A_g nas ligações", "Tension: A_n/A_g at the connections", null), CriteriaFieldKind.Number, string.Empty, null,
                new("Fração da área bruta que sobra na seção dos furos da pior ponta. Vazio com a ligação fora do modelo: A_n = A_g e a barra fica com pendência. 1 em ligação soldada.",
                    "Fraction of the gross area left at the bolt holes of the worst end. Empty with the connection outside the model: A_n = A_g and the member stays pending. 1 for welded connections.", tensionRef)),
            new(TensionKeys.Ct, new("Tração: C_t nas ligações", "Tension: C_t at the connections", null), CriteriaFieldKind.Number, string.Empty, null,
                new("Coeficiente de redução da área líquida pela excentricidade da ligação (cantoneira ou U ligados por uma aba ou pela alma). 1 quando todos os elementos da seção estão ligados.",
                    "Net area reduction coefficient for connection eccentricity (angle or channel connected by one leg or by the web). 1 when every element of the section is connected.", tensionRef)),
        ];
        var by = Buckling(CriteriaKeys.BucklingY, "y");
        var bz = Buckling(CriteriaKeys.BucklingZ, "z");
        var top = new CriteriaField(DeflectionKeys.ColumnTopRatio, new("Topo do pilar: n de H/n", "Column top: n of H/n", null), CriteriaFieldKind.Number, string.Empty, null,
            new("Deslocamento horizontal do topo do pilar em relação à base nas combinações de serviço. Vazio: H/300 com um pavimento; H/400 e h/500 entre pavimentos com dois ou mais.",
                "Horizontal displacement of the column top relative to its base in the serviceability combinations. Empty: H/300 for one storey; H/400 and h/500 between floors for two or more.", annexB));
        var topRare = new CriteriaField(DeflectionKeys.ColumnTopRare, new("Topo do pilar também na combinação rara", "Column top also in the rare combination", null), CriteriaFieldKind.Boolean, string.Empty, false,
            new("Marque quando o deslocamento pode danificar elementos sujeitos à fissuração, como alvenaria. Desmarcado: só as combinações frequentes, quando o modelo as tem.",
                "Check when the displacement may damage elements prone to cracking, such as masonry. Unchecked: only the frequent combinations, when the model has them.", annexB));
        var restrained = new CriteriaField(TorsionKeys.Restrained, new("Travada contra o giro", "Restrained against twist", null), CriteriaFieldKind.Boolean, string.Empty, false,
            new("U, U enrijecido ou cartola com carga no vão: marque quando laje, telha ou travamentos impedem o giro da seção. Desmarcado, a carga fora do centro de torção fica como pendência, porque o cálculo não leva o torque.",
                "Channel, lipped channel or hat with span loads: check when a slab, sheeting or bracing prevents the section from twisting. Unchecked, the load off the shear centre stays pending, because the analysis carries no torque.",
                code == SteelDesignCode.Nbr14762 ? Nbr14762.Ref("9.8.2.2") : Nbr8800.Ref("5.5.2.3")));
        return role switch
        {
            MemberRole.Column => [by, bz, skip, cb, top, topRare, restrained, .. filled, .. slender, .. net, checkOnly],
            MemberRole.Beam => [by, bz, cb, Deflection(CriteriaKeys.DeflectionTotal, 350, false), Deflection(CriteriaKeys.DeflectionActive, null, true), .. runway, .. composite, .. bearing, restrained, .. net, checkOnly],
            MemberRole.Purlin => [by, bz, cb, Deflection(CriteriaKeys.DeflectionTotal, 250, false), Deflection(CriteriaKeys.DeflectionActive, null, true), .. bearing, .. net, checkOnly],
            MemberRole.Brace => [by, bz, skip, restrained, .. slender, .. net, checkOnly],
            MemberRole.Tie => [pretensioned, .. slender, .. net, checkOnly],
            _ => [by, bz, skip, cb, Deflection(CriteriaKeys.DeflectionTotal, null, false), Deflection(CriteriaKeys.DeflectionActive, null, true), pretensioned, restrained, .. runway, .. slender, .. net, checkOnly],
        };
    }
}
