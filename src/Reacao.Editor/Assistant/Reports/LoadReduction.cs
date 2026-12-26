using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// Redução da sobrecarga nos pilares pela NBR 6120:2019 (6.12), a mesma consulta da tela Análise > Redução de
    /// sobrecarga: os pisos com o uso gravado no modelo (sem nada gravado, como a tela: o mais alto é cobertura e os
    /// demais redutíveis) e, em cada trecho de pilar, a força normal do caso pelo solver, o multiplicador e a reduzida.
    /// Só consulta: o cálculo e as verificações seguem com a carga cheia.
    /// </summary>
    public static LoadReductionReport LoadReduction(ModelDocument document, string source, string? caso, int limite = 40)
    {
        var set = Analyze(document);
        if (set.Model is not { } model || !set.HasResults)
            return new LoadReductionReport(source, null, [], [], 0, "O modelo não foi calculado: veja as mensagens.");
        var stacks = Nbr6120Reduction.ColumnStacks(model);
        if (stacks.Count == 0)
            return new LoadReductionReport(source, null, [], [], 0, "Nenhum pilar com mais de um piso: não há o que reduzir.");
        var cases = set.States.Where(s => s.Kind == ResultKind.Case).ToList();
        var chosen = caso is null
            ? cases.FirstOrDefault(c => model.LoadCases.Any(k => k.Name == c.Name && k.Nature == LoadNature.Variable)) ?? cases.FirstOrDefault()
            : cases.FirstOrDefault(c => string.Equals(c.Name, caso, StringComparison.OrdinalIgnoreCase))
              ?? throw new ProposalException($"Caso \"{caso}\" não existe ou não foi calculado; os casos são: {string.Join(", ", cases.Select(c => c.Name))}.");
        if (chosen?.State is not { } state)
            return new LoadReductionReport(source, null, [], [], 0, "Nenhum caso calculado.");

        var elevations = stacks.SelectMany(s => s.FloorElevationsTopDown).Distinct().OrderByDescending(z => z).ToList();
        var floors = elevations.Select((z, i) => document.LoadReductionFloors.FirstOrDefault(f => Math.Abs(f.Elevation - z) < 1e-6)
            ?? new LoadReductionFloor(z, i == 0 ? "cobertura" : "uso redutível", i != 0)).ToList();
        var uses = floors.ToDictionary(f => f.Elevation, f => new FloorUse(f.Use, f.Reducible));
        double Axial(Member m) => state.InternalForcesAt(m.Id, m.Start.Z >= m.End.Z ? 0 : m.Length).N;
        static double R(double v, int d = 2) => Math.Round(v, d);
        var rows = stacks.SelectMany(stack => Nbr6120Reduction.Reduce(Nbr6120.Edition2019.Rules, stack, z => uses[z], Axial)
                .Select(r => new ReducedAxialInfo(r.Member.Id, R(stack.X, 3), R(stack.Y, 3), R(Math.Max(r.Member.Start.Z, r.Member.End.Z), 3),
                    R(r.Axial), R(r.Multiplier, 3), R(r.Reduced))))
            .ToList();
        return new LoadReductionReport(source, chosen.Name,
            [.. floors.Select(f => new FloorUseInfo(R(f.Elevation, 3), f.Use, f.Reducible))],
            [.. rows.OrderByDescending(r => Math.Abs(r.N - r.NReduzida)).Take(Math.Max(1, limite))], rows.Count, null)
        {
            Gravado = !document.LoadReductionFloors.IsEmpty,
        };
    }
}

/// <summary>Redução de sobrecarga: caso, pisos com o uso, trechos de pilar com a maior redução primeiro.</summary>
public sealed record LoadReductionReport(string Arquivo, string? Caso, IReadOnlyList<FloorUseInfo> Pisos, IReadOnlyList<ReducedAxialInfo> Pilares,
    int Total, string? Aviso)
{
    /// <summary>Falso quando os usos dos pisos são os de partida da tela (nada gravado no modelo).</summary>
    public bool Gravado { get; init; }

    public string Norma => "ABNT NBR 6120:2019, 6.12 (consulta: o cálculo segue com a carga cheia)";
}

public sealed record FloorUseInfo(double Cota, string Uso, bool Reduzivel);

/// <summary>Trecho de pilar: barra, posição em planta, cota do topo, N do caso (kN, compressão negativa), multiplicador e N reduzida.</summary>
public sealed record ReducedAxialInfo(int Barra, double X, double Y, double Cota, double N, double Multiplicador, double NReduzida);
