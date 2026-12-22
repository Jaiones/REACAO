using System.Globalization;
using Reacao.Core.Diagnostics;

namespace Reacao.OpenSees;

/// <summary>
/// Diagnósticos da ponte com o OpenSees, no formato do núcleo (<see cref="Diagnostic"/>): código estável, argumentos
/// por nome, elementos a apontar e o texto em português como reserva. A tabela pública, com as frases em PT-BR e
/// EN-US, está em <c>docs/opensees/diagnosticos.md</c>; o teste <c>Codigos_documentados</c> confere as duas.
/// </summary>
public static class BridgeDiagnostics
{
    public const string PythonNotFound = "OPENSEES_PYTHON_NAO_ENCONTRADO";
    public const string NotInstalled = "OPENSEES_NAO_INSTALADO";
    public const string ImportFailed = "OPENSEES_IMPORTACAO_FALHOU";
    public const string NewerVersion = "OPENSEES_VERSAO_NOVA";
    public const string PyPiUnavailable = "OPENSEES_PYPI_INDISPONIVEL";
    public const string TermsNotAccepted = "OPENSEES_TERMOS_NAO_ACEITOS";
    public const string InstallFailed = "OPENSEES_INSTALACAO_FALHOU";
    public const string InstallOnlyPython = "OPENSEES_INSTALACAO_SO_PYTHON";
    public const string ExecutableNotFound = "OPENSEES_EXECUTAVEL_NAO_ENCONTRADO";
    public const string NoEquivalent = "OPENSEES_SEM_EQUIVALENTE";
    public const string ModeBlocked = "OPENSEES_MODO_BLOQUEADO";
    public const string RotationsLocked = "OPENSEES_ROTACOES_TRAVADAS";
    public const string PlaneAsSpace = "OPENSEES_PLANO_EM_3D";
    public const string InclinedSupportPenalty = "OPENSEES_APOIO_INCLINADO_PENALIDADE";
    public const string EndLinkPenalty = "OPENSEES_LIGACAO_PENALIDADE";
    public const string ReducedPrecision = "OPENSEES_MATRIZ_PRECISAO_REDUZIDA";
    public const string Timeout = "OPENSEES_TEMPO_ESGOTADO";
    public const string Canceled = "OPENSEES_CANCELADO";
    public const string ProcessFailed = "OPENSEES_PROCESSO_FALHOU";
    public const string ResultMissing = "OPENSEES_RESULTADO_AUSENTE";
    public const string ResultInvalid = "OPENSEES_RESULTADO_INVALIDO";
    public const string AnalysisFailed = "OPENSEES_ANALISE_FALHOU";
    public const string FullEigenSolver = "OPENSEES_AUTOVALORES_SOLVER_COMPLETO";
    public const string ProcessMessages = "OPENSEES_MENSAGENS";
    public const string VersionChanged = "OPENSEES_VERSAO_DIFERENTE";
    public const string OldVersion = "OPENSEES_VERSAO_ANTIGA";
    public const string OutOfTolerance = "COMPARACAO_FORA_DA_TOLERANCIA";
    public const string NotCompared = "COMPARACAO_NAO_COMPARADO";
    public const string RepeatedModes = "COMPARACAO_MODOS_REPETIDOS";

    /// <summary>Frases de cada código: português (o texto de reserva do diagnóstico) e inglês, com marcadores <c>{nome}</c>.</summary>
    public static IReadOnlyDictionary<string, (string PtBr, string EnUs)> Templates { get; } = new Dictionary<string, (string, string)>
    {
        [PythonNotFound] = ("Python não encontrado. Instale o Python 3 ou indique o caminho do executável.", "Python not found. Install Python 3 or set the path to its executable."),
        [NotInstalled] = ("O OpenSeesPy não está instalado no Python {python}.", "OpenSeesPy is not installed in Python {python}."),
        [ImportFailed] = ("O OpenSeesPy está instalado, mas não carrega: {erro}", "OpenSeesPy is installed but fails to load: {erro}"),
        [NewerVersion] = ("Há uma versão mais nova do OpenSeesPy no PyPI: {nova} (instalada: {instalada}).", "A newer OpenSeesPy is available on PyPI: {nova} (installed: {instalada})."),
        [PyPiUnavailable] = ("Não foi possível consultar a versão mais recente do OpenSeesPy no PyPI: {erro}", "Could not check the latest OpenSeesPy version on PyPI: {erro}"),
        [TermsNotAccepted] = ("A instalação do OpenSees só começa depois do aceite dos termos de uso do OpenSees.", "OpenSees is only installed after its terms of use are accepted."),
        [InstallFailed] = ("A instalação do OpenSeesPy falhou (código {codigo}): {saida}", "OpenSeesPy installation failed (exit code {codigo}): {saida}"),
        [InstallOnlyPython] = ("A instalação automática vale só para o OpenSeesPy; o executável do OpenSees (Tcl) é instalado pelo usuário.", "Automatic installation applies only to OpenSeesPy; the OpenSees (Tcl) executable is installed by the user."),
        [ExecutableNotFound] = ("O executável do OpenSees indicado não foi encontrado ou não respondeu: {caminho}", "The given OpenSees executable was not found or did not answer: {caminho}"),
        [NoEquivalent] = ("Sem equivalente no OpenSees: {recurso}. {motivo}", "No OpenSees equivalent: {recurso}. {motivo}"),
        [ModeBlocked] = ("O modo OpenSees está bloqueado para este modelo: {quantidade} recurso(s) sem equivalente.", "OpenSees mode is blocked for this model: {quantidade} feature(s) without an equivalent."),
        [RotationsLocked] = ("Rotações sem rigidez travadas no script do OpenSees, como o Reação faz, nos nós: {nos}.", "Rotations without stiffness were locked in the OpenSees script, as Reação does, at nodes: {nos}."),
        [PlaneAsSpace] = ("Modelo plano exportado como espacial, com Uy, Rx e Rz impedidos em todos os nós; as propriedades fora do plano que faltam recebem valores que não influem no resultado.", "Plane model exported as a space model with Uy, Rx and Rz restrained at every node; missing out-of-plane properties get values that do not affect the results."),
        [EndLinkPenalty] = ("Ligações de ponta das barras {barras} (força normal, cortante ou torção liberada ou com mola, ou rótula com mola) representadas por nó duplicado e molas nos eixos da barra; os graus rígidos têm penalidade de {fator} vezes a maior rigidez de referência: o resultado difere da ligação exata na ordem de 10⁻⁸.", "End connections of members {barras} (axial, shear or torsion released or with a spring, or a hinge with a spring) represented by a duplicated node and springs in the member axes; rigid degrees use a penalty of {fator} times the largest reference stiffness: results differ from the exact connection by about 1e-8."),
        [InclinedSupportPenalty] = ("Apoio inclinado nos nós {nos} representado por molas de rigidez {rigidez} nos eixos do apoio (penalidade, {fator} vezes a maior rigidez de referência do modelo): o resultado difere do apoio exato na ordem de 1/{fator}.", "Inclined support at nodes {nos} represented by springs of stiffness {rigidez} in the support axes (penalty, {fator} times the largest reference stiffness of the model): results differ from the exact support by about 1/{fator}."),
        [ReducedPrecision] = ("Flambagem \"{analise}\": o executável do OpenSees não devolveu as matrizes com todos os algarismos (printA -ret); os fatores foram calculados das matrizes gravadas em arquivo, com a precisão que o programa gravou, e com a rigidez geométrica só da corda (P-Δ), sem o P-δ dentro da barra.", "Buckling \"{analise}\": the OpenSees executable did not return the matrices with full precision (printA -ret); factors were computed from the matrices written to file, with the precision the program wrote, and with chord-only geometric stiffness (P-Δ), without P-δ within members."),
        [Timeout] = ("O OpenSees passou do tempo limite de {segundos} s e foi interrompido.", "OpenSees exceeded the {segundos} s time limit and was stopped."),
        [Canceled] = ("A execução do OpenSees foi cancelada.", "The OpenSees run was canceled."),
        [ProcessFailed] = ("O processo do OpenSees terminou com erro (código {codigo}): {saida}", "The OpenSees process ended with an error (exit code {codigo}): {saida}"),
        [ResultMissing] = ("O OpenSees terminou sem gravar o arquivo de resultados.", "OpenSees finished without writing the results file."),
        [ResultInvalid] = ("O arquivo de resultados do OpenSees não pôde ser lido: {detalhe}", "The OpenSees results file could not be read: {detalhe}"),
        [AnalysisFailed] = ("O OpenSees não concluiu a análise \"{analise}\": {detalhe}", "OpenSees did not complete analysis \"{analise}\": {detalhe}"),
        [FullEigenSolver] = ("Análise modal \"{analise}\": o solver de autovalores padrão do OpenSees não atendeu ao número de modos pedido e foi usado o solver completo (mais lento).", "Modal analysis \"{analise}\": the default OpenSees eigensolver could not deliver the requested modes; the full solver (slower) was used."),
        [ProcessMessages] = ("O OpenSees escreveu mensagens durante a execução; confira se alguma afeta o resultado: {saida}", "OpenSees wrote messages during the run; check whether any affects the results: {saida}"),
        [VersionChanged] = ("O OpenSees que rodou ({rodou}) não é o que foi localizado ({localizado}).", "The OpenSees that ran ({rodou}) is not the one that was located ({localizado})."),
        [OldVersion] = ("O OpenSees que rodou ({rodou}) é anterior à versão validada ({validada}). Versões antigas podem errar sem avisar (a 3.4 aplica a carga de um trecho na barra inteira): atualize antes de confiar na comparação.", "The OpenSees that ran ({rodou}) is older than the validated version ({validada}). Old versions may be silently wrong (3.4 applies a partial member load to the whole member): update before trusting the comparison."),
        [OutOfTolerance] = ("{grandeza} em \"{analise}\": {quantidade} valor(es) fora da tolerância; maior diferença relativa {maior}.", "{grandeza} in \"{analise}\": {quantidade} value(s) out of tolerance; largest relative difference {maior}."),
        [NotCompared] = ("Não comparado em \"{analise}\": {motivo}", "Not compared in \"{analise}\": {motivo}"),
        [RepeatedModes] = ("Modos {modos} de \"{analise}\" têm períodos repetidos: as formas não foram comparadas uma a uma.", "Modes {modos} of \"{analise}\" have repeated periods: shapes were not compared one by one."),
    };

    /// <summary>Monta o diagnóstico de um código, com o texto em português já preenchido.</summary>
    public static Diagnostic Create(string code, params DiagnosticPart[] parts)
    {
        var template = Templates[code].PtBr;
        var draft = Diagnostic.Create(code, template, parts);
        return draft with { Message = Fill(template, draft.Arguments) };
    }

    /// <summary>Texto do diagnóstico no idioma pedido (<c>en</c> = inglês; qualquer outro = português).</summary>
    public static string Text(Diagnostic diagnostic, string language = "pt")
    {
        if (!Templates.TryGetValue(diagnostic.Code, out var t))
        {
            return diagnostic.Message;
        }

        return Fill(language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? t.EnUs : t.PtBr, diagnostic.Arguments);
    }

    private static string Fill(string template, IReadOnlyList<DiagnosticArgument> arguments)
    {
        foreach (var a in arguments)
        {
            template = template.Replace("{" + a.Name + "}", Format(a.Value), StringComparison.Ordinal);
        }

        return template;
    }

    private static string Format(object value) => value switch
    {
        double d => d.ToString("G6", CultureInfo.InvariantCulture),
        int[] list => string.Join(", ", list),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };
}
