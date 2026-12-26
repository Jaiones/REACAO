using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Edições do vento (5.1d): os dados da NBR 6123 do projeto (formato 15, ADR 0059) e os casos gerados pelo
/// <c>WindCaseGenerator</c> (5.1c, no Reacao.Codes; quem chama gera e passa os casos aqui).
/// </summary>
public static class WindEdits
{
    /// <summary>
    /// Panos do envelope para o vento: todos menos os pisos internos (panos horizontais abaixo do mais alto). Nulo
    /// quando não há piso interno (vale para todos, como antes). Pedido do teste de usuário novo: o prédio gerado tem
    /// panos de piso, que o gerador de vento tomaria por cobertura.
    /// </summary>
    public static IReadOnlyList<int>? EnvelopePanels(ModelDocument d)
    {
        const double tol = 1e-6;
        if (d.LoadPanels.Count == 0)
            return null;
        var top = d.LoadPanels.Values.SelectMany(p => p.Outline).Max(v => v.Z);
        bool Interior(LoadPanel p) => p.Outline.All(v => Math.Abs(v.Z - p.Outline[0].Z) < tol) && p.Outline[0].Z < top - tol;
        return d.LoadPanels.Values.Any(Interior) ? d.LoadPanels.Values.Where(p => !Interior(p)).Select(p => p.Id).Order().ToList() : null;
    }

    /// <summary>Troca os dados de vento do projeto (nulo = sem vento). Os casos já gerados ficam.</summary>
    public static EditCommand Set(WindSettings? wind) =>
        new("edit.setWind", d => Equals(d.Wind, wind) ? d : d with { Wind = wind });

    /// <summary>
    /// Guarda no documento o resultado do túnel virtual (formato 22): cada direção recebida entra no lugar da que tinha
    /// a mesma direção; as outras ficam.
    /// </summary>
    public static EditCommand SetTunnel(IReadOnlyList<WindTunnelDirection> directions) =>
        new("edit.windTunnel", d =>
        {
            var kept = d.WindTunnel.RemoveAll(t => directions.Any(n => n.Direction == t.Direction));
            return d with { WindTunnel = kept.AddRange(directions).Sort((a, b) => a.Direction.CompareTo(b.Direction)) };
        }, directions.Count);

    /// <summary>
    /// Grava os dados e põe os casos gerados no lugar dos de antes, num passo do desfazer. Caso gerado com a mesma
    /// direção e Cpi guarda a chave (as combinações que o usam continuam valendo); gerado antes que não sai agora é
    /// apagado com as referências; caso do usuário (sem origem) nunca muda.
    /// </summary>
    public static EditCommand ApplyGenerated(WindSettings wind, IReadOnlyList<LoadCase> generated) =>
        new("edit.generateWind", d =>
        {
            d = d with { Wind = wind };
            var used = new HashSet<int>();
            foreach (var lc in generated)
            {
                var origin = lc.WindOrigin ?? throw new ArgumentException("Caso gerado sem origem de vento.", nameof(generated));
                var i = d.LoadCases.FindIndex(c => c.WindOrigin == origin && !used.Contains(c.Key));
                if (i >= 0)
                {
                    var old = d.LoadCases[i];
                    used.Add(old.Key);
                    d = d with
                    {
                        LoadCases = d.LoadCases.SetItem(i, old with
                        {
                            Name = lc.Name, Nature = lc.Nature, Description = lc.Description, Loads = ModelBridge.LoadsOf(lc),
                        }),
                    };
                }
                else
                {
                    used.Add(d.NextLoadCaseKey);
                    d = d with
                    {
                        LoadCases = d.LoadCases.Add(new LoadCaseEntry(d.NextLoadCaseKey, lc.Name, lc.IncludeSelfWeight, lc.SelfWeightFactor,
                            ModelBridge.LoadsOf(lc)) { Nature = lc.Nature, Description = lc.Description, WindOrigin = origin }),
                        NextLoadCaseKey = d.NextLoadCaseKey + 1,
                    };
                }
            }

            foreach (var stale in d.LoadCases.Where(c => c.WindOrigin is not null && !used.Contains(c.Key)).Select(c => c.Key).ToList())
                d = PropertyEdits.DeleteLoadCase(stale).Apply(d);
            return AlternativeGroup(d);
        }, generated.Count);

    /// <summary>
    /// Os casos de vento gerados não batem mais com o que o gerador daria agora (a geometria dos panos mudou: alongar um
    /// módulo, subir o pé-direito, apagar um pano). O vento depende de h, a e b, então fica velho sem aviso se ninguém
    /// gerar de novo (revisão do galpão, 25/12). Falso sem dados de vento ou sem casos gerados.
    /// </summary>
    public static bool IsStale(ModelDocument d) => StaleCases(d).Count > 0;

    /// <summary>
    /// Nomes dos casos de vento gravados que não batem com o que o gerador dá hoje, pela geometria ou por mudança do
    /// próprio gerador (ao abrir um arquivo antigo). Se a quantidade de casos mudou ou o gerador recusa o modelo, todos.
    /// </summary>
    public static IReadOnlyList<string> StaleCases(ModelDocument d)
    {
        var stored = d.LoadCases.Where(c => c.WindOrigin is not null).ToList();
        if (d.Wind is null || stored.Count == 0)
            return [];
        IReadOnlyList<LoadCase> generated;
        try
        {
            generated = Reacao.Codes.Wind.WindCaseGenerator.Generate(ModelBridge.ToModel(d)).Cases.Select(c => c.Case).ToList();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return [.. stored.Select(c => c.Name)];
        }

        if (generated.Count != stored.Count)
            return [.. stored.Select(c => c.Name)];
        static string Text(IEnumerable<object> loads) => string.Join(";", loads.OfType<PanelLoad>()
            .OrderBy(l => l.Panel).ThenBy(l => l.Direction).Select(l => $"{l.Panel}:{l.Direction}:{Math.Round(l.Value, 3)}"));
        return [.. stored.Where(s => generated.FirstOrDefault(g => g.WindOrigin == s.WindOrigin) is not { } g
            || Text(s.Loads) != Text(ModelBridge.LoadsOf(g))).Select(s => s.Name)];
    }

    /// <summary>
    /// O Cp guardado do túnel virtual ficou velho: panos novos que o túnel não viu e, quando o túnel guardou as faces da
    /// edificação, a caixa dos panos que não bate mais com a delas (pano movido ou esticado depois de rodar, tolerância
    /// de 5 cm). Apagar pano já tira o Cp dele (<see cref="ModelEdits"/>). Vazio e falso sem túnel.
    /// </summary>
    public static (IReadOnlyList<int> NewPanels, bool Moved) TunnelStale(ModelDocument d)
    {
        if (d.WindTunnel.Count == 0)
            return ([], false);
        var seen = d.WindTunnel.SelectMany(t => t.Panels.Select(p => p.Panel)).ToHashSet();
        var fresh = d.LoadPanels.Keys.Where(id => !seen.Contains(id)).ToList();
        var run = d.WindTunnel.FirstOrDefault(x => x.Building?.Points is { Count: > 0 });
        var outline = d.LoadPanels.Values.Where(p => seen.Contains(p.Id)).SelectMany(p => p.Outline).ToList();
        var moved = false;
        if (run is not null && outline.Count > 0)
        {
            // As faces do túnel são centros de célula: ficam até uma célula de superfície para dentro do contorno dos panos.
            var t = 0.05 + run.Mesh.CellSize / Math.Pow(2, run.Mesh.SurfaceLevel);
            static double[] Box(IReadOnlyList<Vector3> v) =>
                [v.Min(p => p.X), v.Max(p => p.X), v.Min(p => p.Y), v.Max(p => p.Y), v.Max(p => p.Z)];
            var (a, b) = (Box(run.Building!.Points), Box(outline));
            moved = a.Zip(b).Any(x => Math.Abs(x.First - x.Second) > t);
        }

        return (fresh, moved);
    }

    /// <summary>Nome do grupo alternativo dos casos de vento nas barras (Seção 8).</summary>
    public const string MemberGroupName = "Vento nas barras";

    /// <summary>
    /// Casos de vento direto nas barras (Seção 8, <c>MemberWindLoads</c>): entram como casos do usuário de natureza
    /// vento (sem origem, para a geração sobre os panos não os apagar); caso com o mesmo nome é refeito no lugar. Ficam
    /// num grupo alternativo próprio: uma direção de cada vez.
    /// </summary>
    public static EditCommand AddMemberCases(IReadOnlyList<LoadCase> cases) =>
        new("edit.memberWind", d =>
        {
            var keys = new List<int>();
            foreach (var lc in cases)
            {
                var i = d.LoadCases.FindIndex(c => c.Name == lc.Name && c.WindOrigin is null);
                if (i >= 0)
                {
                    keys.Add(d.LoadCases[i].Key);
                    d = d with { LoadCases = d.LoadCases.SetItem(i, d.LoadCases[i] with { Nature = LoadNature.Wind, Loads = ModelBridge.LoadsOf(lc) }) };
                    continue;
                }

                keys.Add(d.NextLoadCaseKey);
                d = d with
                {
                    LoadCases = d.LoadCases.Add(new LoadCaseEntry(d.NextLoadCaseKey, lc.Name, false, 1, ModelBridge.LoadsOf(lc))
                        { Nature = LoadNature.Wind, Description = lc.Description }),
                    NextLoadCaseKey = d.NextLoadCaseKey + 1,
                };
            }

            var old = d.LoadGroups.FirstOrDefault(g => g.Name == MemberGroupName);
            var all = (old?.CaseKeys ?? []).Concat(keys).Where(k => d.LoadCases.Any(c => c.Key == k)).Distinct().ToImmutableArray();
            var groups = d.LoadGroups.Where(g => g.Name != MemberGroupName).ToImmutableList();
            return d with { LoadGroups = all.Length > 1 ? groups.Add(new LoadGroupEntry(MemberGroupName, LoadGroupRelation.Alternative, all)) : groups };
        }, cases.Count);

    /// <summary>Nome do grupo que junta os casos de vento gerados.</summary>
    public const string GroupName = "Vento";

    /// <summary>
    /// Os casos de vento gerados se excluem (uma direção e um C_pi de cada vez): sem o grupo alternativo, a NBR 8681 os
    /// combina como ações independentes e passa de milhares de combinações. O grupo é refeito a cada geração; se o
    /// usuário já pôs algum caso de vento num grupo dele, fica como está.
    /// </summary>
    private static ModelDocument AlternativeGroup(ModelDocument d)
    {
        var groups = d.LoadGroups.Where(g => g.Name != GroupName).ToImmutableList();
        var wind = d.LoadCases.Where(c => c.WindOrigin is not null).Select(c => c.Key).ToImmutableArray();
        if (wind.Length > 1 && !groups.Any(g => g.CaseKeys.Any(wind.Contains)))
            groups = groups.Add(new LoadGroupEntry(GroupName, LoadGroupRelation.Alternative, wind));
        return d with { LoadGroups = groups };
    }
}
