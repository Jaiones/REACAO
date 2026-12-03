using System.Text.Json;
using Reacao.Core.Diagnostics;
using Reacao.Solver;

namespace Reacao.OpenSees;

/// <summary>
/// Leitor: arquivo JSON gravado pelo script → resultados nas grandezas, eixos e sinais do Reação
/// (<c>docs/convencoes.md</c>). O script já grava tudo nessas convenções: deslocamentos e reações nos eixos globais
/// (a reação é a força do nó nos graus fixos mais a das molas); esforços de extremidade nos eixos locais da barra
/// indeformada, na convenção do método da rigidez (forças e momentos que o nó aplica na barra, tirados do
/// <c>globalForce</c> do OpenSees e levados ao fim do trecho rígido). O leitor confere o formato e monta os tipos.
/// </summary>
public static class OpenSeesResultReader
{
    public static EngineResults Read(string json, IReadOnlyList<EngineAnalysis> analyses, OpenSeesInstallation? located = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(analyses);
        var fallback = located?.Engine ?? new EngineInfo(EngineInfo.OpenSeesName, "desconhecida");
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("formato", out var format) || format.GetInt32() != OpenSeesExporter.FormatVersion)
            {
                return EngineResults.Failed(fallback, BridgeDiagnostics.Create(BridgeDiagnostics.ResultInvalid, ("detalhe", "formato desconhecido")));
            }

            var engine = root.GetProperty("motor");
            string? Value(string name) => engine.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var info = new EngineInfo(EngineInfo.OpenSeesName, Value("opensees") ?? "desconhecida", $"OpenSeesPy {Value("openseespy") ?? "?"}, Python {Value("python") ?? "?"}");
            var diagnostics = new List<Diagnostic>();
            if (located?.OpenSeesVersion is { } expected && expected != info.Version)
            {
                diagnostics.Add(BridgeDiagnostics.Create(BridgeDiagnostics.VersionChanged, ("rodou", info.Version), ("localizado", expected)));
            }

            var statics = new List<EngineStaticResult>();
            var modals = new List<EngineModalResult>();
            foreach (var entry in root.GetProperty("analises").EnumerateArray())
            {
                var index = entry.GetProperty("indice").GetInt32();
                if (index < 0 || index >= analyses.Count)
                {
                    return EngineResults.Failed(info, BridgeDiagnostics.Create(BridgeDiagnostics.ResultInvalid, ("detalhe", $"análise {index} fora do pedido")));
                }

                var analysis = analyses[index];
                if (!entry.GetProperty("ok").GetBoolean())
                {
                    diagnostics.Add(BridgeDiagnostics.Create(
                        BridgeDiagnostics.AnalysisFailed,
                        ("analise", analysis.Name),
                        ("detalhe", entry.TryGetProperty("erro", out var error) ? error.GetString() ?? string.Empty : string.Empty)));
                    continue;
                }

                switch (analysis)
                {
                    case StaticAnalysis:
                        statics.Add(new EngineStaticResult(
                            analysis.Name,
                            Table(entry.GetProperty("nos"), 6, (id, v) => new NodeDisplacement(id, v[0], v[1], v[2], v[3], v[4], v[5])),
                            Table(entry.GetProperty("reacoes"), 6, (id, v) => new SupportReaction(id, v[0], v[1], v[2], v[3], v[4], v[5])),
                            Table(entry.GetProperty("barras"), 12, (id, v) => new MemberEndForces(id, v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11]))));
                        break;
                    case ModalRequest:
                        var eigenvalues = entry.GetProperty("autovalores").EnumerateArray().Select(v => v.GetDouble()).ToArray();
                        var shapes = entry.GetProperty("modos").EnumerateArray()
                            .Select(shape => Table(shape, 6, (id, v) => new NodeDisplacement(id, v[0], v[1], v[2], v[3], v[4], v[5])))
                            .ToArray();
                        if (shapes.Length != eigenvalues.Length)
                        {
                            throw new FormatException("número de formas diferente do número de autovalores");
                        }

                        modals.Add(new EngineModalResult(
                            analysis.Name,
                            eigenvalues.Select((lambda, k) => new EngineMode(k + 1, 2 * Math.PI / Math.Sqrt(lambda), shapes[k])).ToArray()));
                        if (entry.TryGetProperty("avisos", out var warnings) && warnings.EnumerateArray().Any(w => w.GetString() == "solver_completo"))
                        {
                            diagnostics.Add(BridgeDiagnostics.Create(BridgeDiagnostics.FullEigenSolver, ("analise", analysis.Name)));
                        }

                        break;
                    default:
                        throw new FormatException($"análise {index} sem leitor");
                }
            }

            return new EngineResults(info, statics, modals, Array.Empty<EngineBucklingResult>(), diagnostics);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            return EngineResults.Failed(fallback, BridgeDiagnostics.Create(BridgeDiagnostics.ResultInvalid, ("detalhe", ex.Message)));
        }
    }

    private static Dictionary<int, T> Table<T>(JsonElement element, int size, Func<int, double[], T> create)
    {
        var table = new Dictionary<int, T>();
        foreach (var p in element.EnumerateObject())
        {
            var values = p.Value.EnumerateArray().Select(v => v.GetDouble()).ToArray();
            if (values.Length != size || values.Any(v => !double.IsFinite(v)))
            {
                throw new FormatException($"valores inválidos em {p.Name}");
            }

            var id = int.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture);
            table[id] = create(id, values);
        }

        return table;
    }
}
