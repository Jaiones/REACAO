namespace Reacao.Core.Validation;

/// <summary>Quando a verificação roda.</summary>
public enum ValidationStage
{
    /// <summary>Em <see cref="ModelValidator.Validate"/>, com o modelo (sem casos de carga).</summary>
    Model,

    /// <summary>Em <see cref="ModelValidator.ValidateLoadCase"/>, uma vez por caso de carga.</summary>
    LoadCase,

    /// <summary>
    /// Só durante a análise, quando o solver monta as cargas ou as matrizes; o problema chega como
    /// <c>InvalidModelException</c> com os <see cref="ModelIssue"/>.
    /// </summary>
    Analysis,
}

/// <summary>
/// Uma verificação do modelo, para a interface mostrar o que foi conferido e passou (✓) ou falhou (✗).
/// </summary>
/// <param name="Code">Código estável da verificação.</param>
/// <param name="TitlePt">Título em português.</param>
/// <param name="TitleEn">Título em inglês.</param>
/// <param name="Stage">Quando roda.</param>
/// <param name="Categories">Categorias de <see cref="ModelIssue.Code"/> que ela emite.</param>
/// <param name="Diagnostics">Códigos de <see cref="ModelIssue.Diagnostic"/> que ela emite (ver docs/diagnosticos.md).</param>
public sealed record ValidationCheck(
    string Code,
    string TitlePt,
    string TitleEn,
    ValidationStage Stage,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Diagnostics)
{
    /// <summary>
    /// Verdadeiro quando algum problema da lista é desta verificação (pela categoria). Problemas só de aviso contam:
    /// filtre por <see cref="ModelIssue.Severity"/> se quiser marcar ✗ só com erro.
    /// </summary>
    public bool Failed(IEnumerable<ModelIssue> issues) => issues.Any(i => Categories.Contains(i.Code));
}

public static partial class ModelValidator
{
    /// <summary>
    /// Todas as verificações, na ordem em que a interface deve listá-las. Cada categoria de <see cref="ModelIssue"/>
    /// pertence a uma só verificação, e cada código de diagnóstico da verificação do modelo aparece em uma só (teste
    /// <c>Verificacoes_cobrem_todos_os_codigos</c>). Mecanismos da estrutura inteira não estão aqui: o solver os acha
    /// na fatoração e os informa como erro da análise.
    /// </summary>
    public static IReadOnlyList<ValidationCheck> Checks { get; } = new ValidationCheck[]
    {
        new("ELEMENTOS", "Modelo com barras, cascas ou sólidos", "Model has members, shells or solids", ValidationStage.Model,
            new[] { "MODELO_VAZIO" }, new[] { "MODELO_VAZIO" }),
        new("APOIOS", "Modelo com apoios", "Model has supports", ValidationStage.Model,
            new[] { "SEM_APOIOS", "PARTE_SEM_APOIO" }, new[] { "SEM_APOIOS", "PARTE_SEM_APOIO" }),
        new("COORDENADAS", "Coordenadas dos nós", "Node coordinates", ValidationStage.Model,
            new[] { "NO_INVALIDO" }, new[] { "NO_COORDENADA_INVALIDA" }),
        new("NOS_COINCIDENTES", "Nós coincidentes", "Coincident nodes", ValidationStage.Model,
            new[] { "NOS_COINCIDENTES" }, new[] { "NOS_COINCIDENTES" }),
        new("NOS_SOLTOS", "Nós sem elemento", "Nodes without elements", ValidationStage.Model,
            new[] { "NO_SOLTO" }, new[] { "NO_SOLTO" }),
        new("MODELO_PLANO", "Nós, barras e apoios no plano do modelo plano", "Nodes, members and supports in the plane of a plane model", ValidationStage.Model,
            new[] { "FORA_DO_PLANO" }, new[] { "NO_FORA_DO_PLANO", "BARRA_GIRO_EM_MODELO_PLANO", "BARRA_TRECHO_RIGIDO_FORA_DO_PLANO", "APOIO_INCLINADO_FORA_DO_PLANO" }),
        new("GEOMETRIA_DAS_BARRAS", "Comprimento e sobreposição das barras", "Member length and overlap", ValidationStage.Model,
            new[] { "BARRA_COMPRIMENTO_NULO", "BARRAS_SOBREPOSTAS", "BARRAS_COMPOSTAS_POUCO_DIVIDIDAS" },
            new[] { "BARRA_COMPRIMENTO_NULO", "BARRAS_SOBREPOSTAS", "NO_SOBRE_BARRA", "BARRAS_COMPOSTAS_POUCO_DIVIDIDAS" }),
        new("PROPRIEDADES_DAS_BARRAS", "Seção, material e base elástica das barras", "Member section, material and elastic foundation", ValidationStage.Model,
            new[] { "PROPRIEDADE_INVALIDA", "COMBINACAO_NAO_SUPORTADA" },
            new[]
            {
                "BARRA_AREA_OU_E", "BARRA_FATOR_DE_RIGIDEZ", "BARRA_VARIAVEL_AREA", "BARRA_VARIAVEL_POSICAO", "BARRA_VARIAVEL_COM_BASE", "BARRA_BASE_NEGATIVA",
                "BARRA_SEM_IY", "BARRA_SEM_IZ", "BARRA_VARIAVEL_SEM_IZ", "BARRA_SEM_J_OU_G", "BARRA_SEM_CW",
                "BARRA_AREA_DE_CISALHAMENTO_NEGATIVA", "BARRA_TIMOSHENKO_SEM_G",
            }),
        new("LIGACOES_DAS_BARRAS", "Ligações e liberações das barras", "Member end connections and releases", ValidationStage.Model,
            new[] { "LIGACAO_INVALIDA", "LIBERACAO_NAS_DUAS_PONTAS", "LIBERACOES_INSTAVEIS" },
            new[] { "BARRA_LIGACAO_INVALIDA", "BARRA_LIBERACAO_NAS_DUAS_PONTAS", "BARRA_LIBERACOES_INSTAVEIS", "BARRA_MECANISMO_INTERNO" }),
        new("CASCAS", "Cascas", "Shells", ValidationStage.Model,
            new[] { "CASCA_INVALIDA", "CASCA_EMPENADA" },
            new[]
            {
                "CASCA_EM_MODELO_PLANO", "CASCA_ESPESSURA_E_G", "CASCA_ESPESSURA", "CASCA_POISSON_INVALIDO", "CASCA_ORTOTROPIA_INVALIDA",
                "CASCA_FATOR_DE_RIGIDEZ", "CASCA_ESPESSURA_DE_FLEXAO", "CASCA_DIRECAO_DO_MATERIAL", "CASCA_DEGENERADA", "CASCA_JACOBIANO",
                "CASCA_EMPENADA",
            }),
        new("SOLIDOS", "Sólidos", "Solids", ValidationStage.Model,
            new[] { "SOLIDO_INVALIDO" }, new[] { "SOLIDO_EM_MODELO_PLANO", "SOLIDO_MATERIAL_INVALIDO", "SOLIDO_DEGENERADO", "SOLIDO_JACOBIANO" }),
        new("EIXOS_DOS_APOIOS", "Eixos dos apoios inclinados", "Inclined support axes", ValidationStage.Model,
            new[] { "EIXOS_DE_APOIO_INVALIDOS" }, new[] { "APOIO_EIXOS_INVALIDOS" }),
        new("MOLAS_DOS_APOIOS", "Molas dos apoios em graus soltos", "Support springs on free directions", ValidationStage.Model,
            new[] { "MOLA_EM_GRAU_FIXO" }, new[] { "MOLA_EM_GRAU_FIXO" }),
        new("RESTRICOES", "Igualdades e corpos rígidos", "Equal-DOF and rigid-body constraints", ValidationStage.Model,
            new[] { "RESTRICAO_INVALIDA" },
            new[] { "RESTRICAO_POUCOS_NOS", "RESTRICAO_DEPENDENCIA_DUPLA", "RESTRICAO_DEPENDENTE_APOIADO", "RESTRICAO_DIAFRAGMA_E_OUTRA", "RESTRICAO_ENCADEADA" }),
        new("ESTACAS", "Estacas em grupo", "Pile groups", ValidationStage.Model,
            new[] { "GRUPO_DE_ESTACAS_INVALIDO", "ESTACAS_SEM_GRUPO" }, new[] { "GRUPO_DE_ESTACAS_INVALIDO", "ESTACAS_SEM_GRUPO" }),
        new("DIAFRAGMAS", "Diafragmas rígidos", "Rigid diaphragms", ValidationStage.Model,
            new[] { "DIAFRAGMA_INVALIDO" },
            new[] { "DIAFRAGMA_POUCOS_NOS", "DIAFRAGMA_NO_REPETIDO", "DIAFRAGMA_FORA_DA_COTA", "DIAFRAGMA_APOIO_INCLINADO", "DIAFRAGMA_APOIO_NO_PLANO" }),
        new("COMBINACOES", "Casos com carga nas combinações", "Loaded cases in the combinations", ValidationStage.Model,
            new[] { "CASO_FORA_DAS_COMBINACOES" }, new[] { "CASO_FORA_DAS_COMBINACOES" }),
        new("CARGAS", "Cargas dos casos", "Load case loads", ValidationStage.LoadCase,
            new[] { "CARGA_FORA_DO_MODELO", "CARGA_NAO_FINITA" }, new[] { "CARGA_FORA_DO_MODELO", "CARGA_PESO_PROPRIO_NAO_FINITO", "CARGA_NAO_FINITA" }),
        new("CARGAS_NO_PLANO", "Cargas no plano do modelo plano", "Loads in the plane of a plane model", ValidationStage.Analysis,
            new[] { "CARGA_FORA_DO_PLANO" }, new[] { "CARGA_FORA_DO_PLANO" }),
    };
}
