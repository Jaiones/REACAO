using Reacao.Core.Diagnostics;

namespace Reacao.OpenSees;

/// <summary>Linha do quadro da verificação cruzada: uma grandeza de uma análise.</summary>
/// <param name="StepId">Identificador estável do passo na trilha de cálculo (ADR 0019), por exemplo <c>opensees.comparacao.period</c>.</param>
/// <param name="WorstLocation">Onde está a maior diferença ("nó 4, Ux").</param>
public sealed record CrossCheckRow(
    string StepId,
    ComparedQuantity Quantity,
    string QuantityName,
    string Analysis,
    int Count,
    double Tolerance,
    double MaxAbsoluteDifference,
    double MaxRelativeDifference,
    bool Agrees,
    string? WorstLocation,
    double? WorstReference,
    double? WorstOther);

/// <summary>
/// Dados da seção "Verificação cruzada" do memorial (ADR 0017, item 5; ADR 0019, estrutura da apostila, item 5): os
/// dois motores com as versões, a tolerância, o quadro de diferenças, os maiores desvios e as explicações com as
/// referências. É dado: não sabe se vai virar tela, HTML ou PDF. Os identificadores são estáveis para que a trilha de
/// cálculo (v0.4) possa apontar para cada linha.
/// </summary>
public sealed record CrossCheckSection(
    string Id,
    EngineInfo ReferenceEngine,
    EngineInfo OtherEngine,
    bool Compared,
    bool Agrees,
    double DefaultTolerance,
    IReadOnlyList<CrossCheckRow> Rows,
    IReadOnlyList<ComparisonItem> LargestDeviations,
    IReadOnlyList<FormulationDifference> Explanations,
    IReadOnlyList<BookReference> Bibliography,
    IReadOnlyList<Diagnostic> Notes);

/// <summary>Monta os dados da seção "Verificação cruzada" a partir de uma comparação.</summary>
public static class CrossCheck
{
    public const string SectionId = "verificacao-cruzada";

    public static CrossCheckSection From(ComparisonReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var rows = report.Summaries.Select(s => new CrossCheckRow(
            "opensees.comparacao." + s.Quantity.ToString().ToLowerInvariant(),
            s.Quantity,
            EngineComparer.QuantityName(s.Quantity),
            s.Analysis,
            s.Count,
            s.Tolerance,
            s.MaxAbsoluteDifference,
            s.MaxRelativeDifference,
            s.Agrees,
            s.Worst?.Location,
            s.Worst?.Reference,
            s.Worst?.Other)).ToArray();
        var bibliography = report.Explanations.SelectMany(e => e.References).DistinctBy(r => r.Id).OrderBy(r => r.Id, StringComparer.Ordinal).ToArray();
        return new CrossCheckSection(
            SectionId,
            report.Reference,
            report.Other,
            !report.IsEmpty,
            report.Agrees,
            report.Options.RelativeTolerance,
            rows,
            report.LargestDeviations,
            report.Explanations,
            bibliography,
            report.Diagnostics);
    }
}
