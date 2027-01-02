using Reacao.Codes.Design;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    private static readonly HashSet<string> LostLoadCodes = ["CARGA_FORA_DO_MODELO", "CARGA_FORA_DO_PLANO", "CASO_FORA_DAS_COMBINACOES"];
    private static readonly HashSet<string> LooseCodes = ["NO_SOLTO", "NOS_SOLTOS", "NOS_COINCIDENTES", "NO_SOBRE_BARRA", "PARTE_SEM_APOIO", "SEM_APOIOS"];

    /// <summary>
    /// Revisão do modelo antes de entregar: o que se perde ou fica de fora sem parar o cálculo. Junta numa lista só as
    /// mensagens do cálculo que dizem isso (cargas sem destino, nós soltos, panos sem vento), o que as verificações de
    /// barra não cobrem (<see cref="DesignCoverage"/>) e as barras não verificadas ou que atendem com pendência, com as
    /// mesmas regras da tela. Só leitura; nada é calculado aqui além do que o solver e a norma já dão.
    /// </summary>
    public static ReviewReport Review(ModelDocument document, string source)
    {
        var result = Analyze(document);
        var messages = Messages(result);
        var lost = messages.Where(m => LostLoadCodes.Contains(m.Codigo) || IsLostByAnalysis(m)).ToList();
        var loose = messages.Where(m => LooseCodes.Contains(m.Codigo)).ToList();
        var wind = messages.Where(m => m.Codigo is "PANO_SEM_VENTO" or "VOLUME_SEM_VENTO" or "FACE_SEM_VENTO").Select(m => m.Texto).ToList();
        if (document.LoadPanels.Count > 0 && !document.LoadCases.Any(c => c.WindOrigin is not null))
            wind.Add($"{document.LoadPanels.Count} pano(s) de carga e nenhum caso de vento gerado: proponha gerar_vento ou confirme que não há vento.");

        var model = ModelOf(document);
        var notChecked = new List<int>();
        var pending = new List<string>();
        var tubeJoints = new List<string>();
        string? checksNotice = null;
        if (result.Model is null)
            checksNotice = "O modelo não calculou: as verificações não rodaram (veja as mensagens).";
        else if (new ResultDesignForces(result) is var forces && !forces.Combinations.Any(c => c.Ultimate))
            checksNotice = NoUltimate(document, result);
        else
        {
            var (results, _) = Design(model, forces, null);
            tubeJoints = TubeJointPendencies(model, forces);
            notChecked.AddRange(results.Where(r => r.Status == CheckStatus.NotChecked).Select(r => r.MemberId).Order());
            // Uma linha por pendência, com as barras dela: barra a barra, a árvore de Natal de teste passava de 150 kB.
            pending.AddRange(results.Where(r => r.Pending().Count > 0)
                .GroupBy(r => string.Join("; ", r.Pending().Select(n => n.Message)))
                .Select(g => (Ids: g.Select(r => r.MemberId).Order().ToList(), Text: g.Key))
                .OrderBy(g => g.Ids[0])
                .Select(g => $"{(g.Ids.Count == 1 ? "barra" : "barras")} {string.Join(", ", g.Ids)}: {g.Text}"));
        }

        // Ligações e fundações pela mesma regra: sem verificação é "não verificada", nunca "atende".
        var connections = document.Connections.IsEmpty ? []
            : Connections(document, source).Ligacoes.Where(c => c.Situacao == "não verificada").Select(c => c.Ligacao).ToList();
        var foundations = document.Foundations.IsEmpty ? []
            : Foundations(document, source).Fundacoes.Where(f => f.Situacao is null or "não verificada").Select(f => f.Fundacao).ToList();

        var used = lost.Concat(loose).Select(m => m.Codigo).Append("PANO_SEM_VENTO").Append("VOLUME_SEM_VENTO").Append("FACE_SEM_VENTO").ToHashSet();
        var others = messages.Where(m => !used.Contains(m.Codigo) && !IsLostByAnalysis(m)
            && m.Severidade is nameof(MessageSeverity.Error) or nameof(MessageSeverity.Warning)).ToList();
        var omitted = new ReviewChecks([.. DesignCoverage.Outside(model), .. tubeJoints], notChecked, pending, checksNotice)
        {
            LigacoesNaoVerificadas = connections,
            FundacoesNaoVerificadas = foundations,
        };
        var findings = Findings(document, model);
        var clean = findings.Count == 0 && lost.Count == 0 && loose.Count == 0 && wind.Count == 0 && others.Count == 0 && omitted.Fora.Count == 0
            && notChecked.Count == 0 && pending.Count == 0 && checksNotice is null && connections.Count == 0 && foundations.Count == 0;
        return new ReviewReport(source, clean, lost, loose, wind, omitted, others) { Achados = findings };
    }

    // As cargas que o modelo de análise deixa de fora chegam como nota MODELO_DE_ANALISE (AnalysisModel.Notes não tem
    // código por assunto): estas são as frases dele que dizem carga perdida.
    private static bool IsLostByAnalysis(MessageInfo m) =>
        m.Codigo == "MODELO_DE_ANALISE" && (m.Texto.Contains("ignorada", StringComparison.Ordinal)
            || m.Texto.Contains("ficaram fora", StringComparison.Ordinal));
}

/// <summary>
/// Revisão do modelo: <c>Limpo</c> só quando nada abaixo tem item. Cargas sem destino (fora do modelo, fora das
/// combinações, de pano sem barra), nós soltos ou partes sem apoio, panos sem vento, o que as verificações deixam de
/// fora e as demais mensagens de erro ou aviso do cálculo.
/// </summary>
public sealed record ReviewReport(string Arquivo, bool Limpo, IReadOnlyList<MessageInfo> CargasSemDestino, IReadOnlyList<MessageInfo> NosSoltos,
    IReadOnlyList<string> PanosSemVento, ReviewChecks VerificacoesOmitidas, IReadOnlyList<MessageInfo> OutrasMensagens)
{
    /// <summary>O que um revisor apontaria (<see cref="AssistantReports.Findings"/>), cada item com a tela onde se confere.</summary>
    public IReadOnlyList<ReviewFinding> Achados { get; init; } = [];
}

/// <summary>
/// O que não foi verificado: partes do modelo fora das verificações de barra, barras não verificadas, barras que
/// atendem com pendência (com o que falta) e, se as verificações não rodaram, o motivo.
/// </summary>
public sealed record ReviewChecks(IReadOnlyList<string> Fora, IReadOnlyList<int> BarrasNaoVerificadas, IReadOnlyList<string> BarrasComPendencia,
    string? Aviso)
{
    public IReadOnlyList<int> LigacoesNaoVerificadas { get; init; } = [];
    public IReadOnlyList<int> FundacoesNaoVerificadas { get; init; } = [];
}
