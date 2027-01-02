namespace Reacao.Core.Model;

/// <summary>Motor oficial da análise do projeto (ADR 0017).</summary>
public enum AnalysisEngine
{
    /// <summary>Motor próprio do Reação. Padrão.</summary>
    Reacao,

    /// <summary>OpenSees, motor externo instalado na máquina do usuário.</summary>
    OpenSees,

    /// <summary>Os dois motores, com os resultados lado a lado e as diferenças.</summary>
    Comparison,
}

/// <summary>Formulação da massa na análise modal.</summary>
public enum ModalMassFormulation
{
    /// <summary>Massa consistente (padrão do motor).</summary>
    Consistent,

    /// <summary>Massa concentrada nos nós.</summary>
    Lumped,
}

/// <summary>Caso de carga com um fator (origem das massas a partir das cargas).</summary>
public sealed record CaseFactor(LoadCase Case, double Factor);

/// <summary>Análise de 2ª ordem P-Delta (ADR 0050; máximo de iterações no formato 13, ADR 0057).</summary>
public sealed record PDeltaSettings
{
    /// <summary>Verdadeiro para analisar as combinações com P-Delta.</summary>
    public bool Enabled { get; init; }

    /// <summary>Variação relativa do esforço normal aceita entre duas iterações (padrão 10⁻⁶: no prédio de 8 pavimentos muda
    /// deslocamentos e esforços menos de 10⁻⁸ em relação a 10⁻⁹ e poupa ~20% do tempo).</summary>
    public double Tolerance { get; init; } = 1e-6;

    /// <summary>Máximo de iterações (1 ou mais); o padrão é o do motor (<c>PDeltaAnalysis.DefaultMaxIterations</c>).</summary>
    public int MaxIterations { get; init; } = 50;

    /// <summary>
    /// Verdadeiro para uma rigidez geométrica só, a da combinação de maior carga vertical em P-Delta, usada em todos os
    /// casos, que então se somam (como o caso de P-Delta do SAP2000/ETABS): bem mais rápido, aproximado onde a combinação
    /// comprime mais um pilar que a de referência. Falso (padrão): cada combinação itera o próprio P-Delta.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] // desligado não muda o arquivo
    public bool SingleGeometricStiffness { get; init; }
}

/// <summary>Análise modal (ADR 0050), com os parâmetros de <c>ModalAnalysis.Run</c> e <c>ModalOptions</c> do motor.</summary>
public sealed record ModalSettings
{
    /// <summary>Número de modos.</summary>
    public int Modes { get; init; } = 12;

    /// <summary>Massa consistente ou concentrada.</summary>
    public ModalMassFormulation Mass { get; init; }

    /// <summary>Verdadeiro para contar a massa dos materiais das barras, cascas e sólidos.</summary>
    public bool MaterialMass { get; init; } = true;

    /// <summary>Inércia de rotação da seção na massa consistente das barras.</summary>
    public bool RotaryInertia { get; init; }

    /// <summary>Origem das massas a partir das cargas: casos e fatores (por exemplo g + ψ2·q); vazio = nenhuma.</summary>
    public IReadOnlyList<CaseFactor> MassFromLoads { get; init; } = Array.Empty<CaseFactor>();

    /// <summary>Aceleração da gravidade para converter as cargas em massa (m/s²).</summary>
    public double Gravity { get; init; } = 9.80665;

    /// <summary>Caso cujo esforço normal entra na rigidez (P-Delta); nulo = rigidez linear.</summary>
    public LoadCase? StiffnessCase { get; init; }

    /// <summary>Igualdade pelo conteúdo da lista de massas (registro com lista).</summary>
    public bool Equals(ModalSettings? other) =>
        other is not null && Modes == other.Modes && Mass == other.Mass && MaterialMass == other.MaterialMass
        && RotaryInertia == other.RotaryInertia && MassFromLoads.SequenceEqual(other.MassFromLoads)
        && Gravity.Equals(other.Gravity) && ReferenceEquals(StiffnessCase, other.StiffnessCase);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Modes, Mass, MaterialMass, RotaryInertia, MassFromLoads.Count, Gravity);
}

/// <summary>Flambagem linear (ADR 0050): número de modos e o caso ou a combinação que dá os esforços normais.</summary>
public sealed record BucklingSettings
{
    /// <summary>Número de modos.</summary>
    public int Modes { get; init; } = 1;

    /// <summary>Caso de carga; nulo quando é uma combinação ou ainda não foi escolhido.</summary>
    public LoadCase? Case { get; init; }

    /// <summary>Nome da combinação (a análise usa o caso único equivalente); nulo quando é um caso.</summary>
    public string? Combination { get; init; }
}

/// <summary>
/// Escolhas de análise que são do projeto e vão no arquivo: o motor oficial (formato 5) e os parâmetros de P-Delta,
/// modal e flambagem (formato 7, ADR 0050). Os dados da máquina (caminho do Python, versão instalada do OpenSees,
/// aceite dos termos) não entram aqui: ficam nas preferências do usuário.
/// </summary>
public sealed record AnalysisSettings
{
    /// <summary>Motor oficial; o padrão é o Reação.</summary>
    public AnalysisEngine Engine { get; init; } = AnalysisEngine.Reacao;

    /// <summary>P-Delta.</summary>
    public PDeltaSettings PDelta { get; init; } = DefaultPDelta;

    /// <summary>Modal.</summary>
    public ModalSettings Modal { get; init; } = DefaultModal;

    /// <summary>Flambagem.</summary>
    public BucklingSettings Buckling { get; init; } = DefaultBuckling;

    /// <summary>
    /// Divisões iguais de cada barra de pórtico no P-Delta, na flambagem e na modal (formato 13, ADR 0057;
    /// <c>PanelMesher.SubdivideMembers</c>). 1 = barra inteira, o padrão.
    /// </summary>
    public int MemberDivisions { get; init; } = 1;

    /// <summary>Imperfeição geométrica inicial por desaprumo no cálculo (formato 16, ADR 0240); nula = nenhuma.</summary>
    public SwayImperfection? Imperfection { get; init; }

    /// <summary>
    /// Efeito construtivo: os casos de natureza permanente entram pavimento a pavimento (cada andar carrega só a
    /// estrutura construída até ele) em vez de agir de uma vez sobre o prédio pronto. Falso = carga de uma vez.
    /// </summary>
    public bool ConstructionSequence { get; init; }

    /// <summary>
    /// Redução das cargas variáveis de uso nos pilares (NBR 6120:2019, 6.12): a força normal de dimensionamento dos
    /// trechos de pilar usa a dos casos variáveis de uso reduzida pelos pisos de <see cref="StructuralModel.LoadReductionFloors"/>.
    /// Falso = sem redução (a tela de redução segue só como consulta).
    /// </summary>
    public bool LoadReduction { get; init; }

    /// <summary>
    /// Trecho rígido no cruzamento de viga e pilar de concreto (NBR 6118:2023, 14.6.2.1): do eixo do pilar até 0,3·h da viga antes da
    /// face (<c>BeamColumnJoints</c>). Falso = barras de eixo a eixo.
    /// </summary>
    public bool RigidJoints { get; init; }

    /// <summary>
    /// Pilar de concreto alongado: a viga que chega na direção fina dele só mobiliza uma faixa da largura
    /// (<c>BeamColumnJoints</c>). Falso = a largura inteira, com engaste maior na viga e menos momento no vão.
    /// </summary>
    public bool FlexibleWideColumns { get; init; }

    /// <summary>
    /// Rigidez lateral que a telha dá às terças, em kN/m por metro de terça: uma mola no eixo y local de cada terça (papel
    /// <see cref="MemberRole.Purlin"/>), em cada nó dela, com a metade do comprimento das peças vizinhas. Nula = sem mola, o
    /// padrão: nem toda telha trava a terça, e o valor vem do fabricante ou de ensaio (a rigidez ao cisalhamento do
    /// diafragma). Gravada só quando informada.
    /// </summary>
    public double? SheetingLateralStiffness { get; init; }

    private static readonly PDeltaSettings DefaultPDelta = new();
    private static readonly ModalSettings DefaultModal = new();
    private static readonly BucklingSettings DefaultBuckling = new();

    /// <summary>Problemas nos valores (vazio quando estão certos).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (PDelta.Tolerance <= 0)
        {
            errors.Add("P-Delta: a tolerância precisa ser maior que zero.");
        }

        if (PDelta.MaxIterations < 1)
        {
            errors.Add("P-Delta: o máximo de iterações precisa ser 1 ou mais.");
        }

        if (Imperfection is { } imp && (!double.IsFinite(imp.X) || !double.IsFinite(imp.Y) || imp.X == 0 && imp.Y == 0 || !(imp.Ratio > 0)))
        {
            errors.Add("Imperfeição geométrica: informe a direção horizontal e uma razão maior que zero.");
        }

        if (MemberDivisions < 1)
        {
            errors.Add("As divisões por barra precisam ser 1 ou mais.");
        }

        if (SheetingLateralStiffness is { } k && !(k > 0 && double.IsFinite(k)))
        {
            errors.Add("Mola lateral da telha nas terças: informe uma rigidez maior que zero (kN/m por metro de terça).");
        }

        if (Modal.Modes < 1 || Buckling.Modes < 1)
        {
            errors.Add("O número de modos precisa ser 1 ou mais.");
        }

        if (Modal.Gravity <= 0)
        {
            errors.Add("Modal: a gravidade precisa ser maior que zero.");
        }

        if (Buckling.Case is not null && Buckling.Combination is not null)
        {
            errors.Add("Flambagem: escolha um caso ou uma combinação, não os dois.");
        }

        return errors;
    }

    /// <summary>Verdadeiro quando tudo está no padrão (o arquivo omite o bloco).</summary>
    public bool IsDefault => this == Default;

    /// <summary>Configuração padrão: motor do Reação.</summary>
    public static AnalysisSettings Default { get; } = new();

    /// <summary>Código do motor no arquivo: <c>reacao</c>, <c>opensees</c> ou <c>comparacao</c>.</summary>
    public static string Code(AnalysisEngine engine) => engine switch
    {
        AnalysisEngine.Reacao => "reacao",
        AnalysisEngine.OpenSees => "opensees",
        AnalysisEngine.Comparison => "comparacao",
        _ => throw new ArgumentOutOfRangeException(nameof(engine)),
    };

    /// <summary>Motor pelo código do arquivo; falso quando o código não é conhecido.</summary>
    public static bool TryParse(string? code, out AnalysisEngine engine)
    {
        foreach (var e in Enum.GetValues<AnalysisEngine>())
        {
            if (string.Equals(Code(e), code, StringComparison.Ordinal))
            {
                engine = e;
                return true;
            }
        }

        engine = AnalysisEngine.Reacao;
        return false;
    }
}
