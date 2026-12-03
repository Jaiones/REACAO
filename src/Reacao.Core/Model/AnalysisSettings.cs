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

/// <summary>
/// Escolhas de análise que são do projeto e vão no arquivo. Hoje só o motor oficial. Os dados da máquina (caminho
/// do Python, versão instalada do OpenSees, aceite dos termos) não entram aqui: ficam nas preferências do usuário.
/// </summary>
public sealed record AnalysisSettings
{
    /// <summary>Motor oficial; o padrão é o Reação.</summary>
    public AnalysisEngine Engine { get; init; } = AnalysisEngine.Reacao;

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
