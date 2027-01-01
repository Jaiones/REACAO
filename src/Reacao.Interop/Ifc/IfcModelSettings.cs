using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Interop.Ifc;

/// <summary>
/// Dados do projeto que não pertencem a nenhum elemento (análise, vento, critérios, níveis, eixos, perfis definidos,
/// dados da obra, nível das correções). Vão no conjunto Reacao_Model do modelo analítico, no próprio formato do
/// .reacao (com o número do formato, para a leitura migrar), e voltam quando o IFC é do Reação.
/// </summary>
internal static class IfcModelSettings
{
    public static string Write(StructuralModel m)
    {
        var s = new StructuralModel(m.Space)
        {
            Analysis = m.Analysis,
            Wind = m.Wind,
            NeighborBuildings = m.NeighborBuildings,
            WindTunnel = m.WindTunnel,
            LoadReductionFloors = m.LoadReductionFloors,
            ProfileDefinitions = m.ProfileDefinitions,
            SavedFixLevel = m.SavedFixLevel,
            Criteria = m.Criteria,
            Project = m.Project,
        };
        foreach (var c in m.DesignCriteria)
            s.SetDesignCriterion(c);
        foreach (var l in m.Levels)
            s.AddLevel(l);
        foreach (var a in m.GridAxes)
            s.AddGridAxis(a);
        return ModelFile.ToJson(s);
    }

    // O que o IFC leva por conta própria, o que vai em Settings, e o que não pode voltar: cascas, sólidos e vínculos usam
    // nós que o IFC analítico não leva; panos voltam como cargas repartidas nas barras; desenho de fundo pesa.
    private static readonly HashSet<string> NotElements = new(StringComparer.Ordinal)
    {
        "program", "format", "space", "materials", "sections", "nodes", "members", "supports", "plates", "combinations",
        "loadCases", "shells", "solids", "diaphragms", "rigidBodies", "equalConstraints", "underlays", "assistant", "assistente",
    };

    /// <summary>
    /// Fundações, escadas, ligações, grupos, armaduras e o resto do .reacao que aponta para nós e barras pelo número, no
    /// formato do .reacao; nulo quando o modelo não tem nada disso. O IFC guarda os números dos nós e das barras no nome.
    /// </summary>
    public static string? Elements(StructuralModel m, string settings)
    {
        var root = JsonNode.Parse(ModelFile.ToJson(m))!.AsObject();
        // Lista vazia em Settings (o .reacao grava algumas sempre) não é dado levado.
        var carried = JsonNode.Parse(settings)!.AsObject().Where(p => p.Value is not JsonArray { Count: 0 }).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        var own = new JsonObject { ["format"] = ModelFile.FormatVersion };
        foreach (var (key, value) in root)
            if (!NotElements.Contains(key) && !carried.Contains(key) && value is not null)
                own[key] = value.DeepClone();
        // Cargas de pano e de escada dos casos, pelo nome do caso: no IFC o pano vai repartido nas barras, e a escada não vai.
        var cases = new JsonArray();
        foreach (var c in root["loadCases"]?.AsArray() ?? [])
        {
            if (c?["panelLoads"] is JsonArray { Count: > 0 } || c?["stairLoads"] is JsonArray { Count: > 0 })
                cases.Add(new JsonObject { ["name"] = c!["name"]!.DeepClone(), ["panelLoads"] = c["panelLoads"]?.DeepClone(), ["stairLoads"] = c["stairLoads"]?.DeepClone() });
        }

        if (cases.Count > 0)
            own[CaseLoads] = cases;
        return own.Count == 1 ? null : own.ToJsonString();
    }

    /// <summary>
    /// Junta ao modelo lido os dados de <see cref="Elements"/>. O que aponta para nó ou barra que sumiu (arquivo editado
    /// em outro programa) fica de fora, um grupo de dados por vez, com aviso.
    /// </summary>
    private const string CaseLoads = "caseLoads";

    /// <param name="panelShares">Por caso, as cargas lidas de ações com a marca de pano (lista do .reacao e posição), que saem quando o pano volta.</param>
    public static StructuralModel Merge(string json, StructuralModel m, List<string> warnings, IReadOnlyDictionary<string, List<(string List, int Index)>> panelShares)
    {
        JsonObject own;
        try
        {
            own = JsonNode.Parse(json)!.AsObject();
        }
        catch (System.Text.Json.JsonException e)
        {
            warnings.Add($"Conjunto {IfcNames.ModelSet}: fundações, ligações e grupos não lidos ({e.Message}).");
            return m;
        }

        if ((int?)own["format"] != ModelFile.FormatVersion)
        {
            warnings.Add($"Conjunto {IfcNames.ModelSet}: fundações, ligações e grupos gravados no formato {own["format"]}, e este Reação lê o {ModelFile.FormatVersion} por esse caminho; ficaram de fora.");
            return m;
        }

        // Cargas dos casos por último: apontam para os panos e as escadas.
        var keys = own.Select(p => p.Key).Where(k => k is not "format" and not CaseLoads).Append(CaseLoads).Where(own.ContainsKey).ToList();
        var baseJson = ModelFile.ToJson(m);
        StructuralModel? With(IEnumerable<string> chosen)
        {
            var root = JsonNode.Parse(baseJson)!.AsObject();
            foreach (var k in chosen)
            {
                if (k != CaseLoads)
                {
                    root[k] = own[k]!.DeepClone();
                    continue;
                }

                foreach (var entry in own[k]!.AsArray())
                {
                    var name = (string?)entry?["name"];
                    if (root["loadCases"]?.AsArray().FirstOrDefault(c => (string?)c?["name"] == name) is not JsonObject c)
                        return null;
                    c["panelLoads"] = entry!["panelLoads"]?.DeepClone();
                    c["stairLoads"] = entry["stairLoads"]?.DeepClone();
                    foreach (var (list, index) in panelShares.GetValueOrDefault(name!) ?? [])
                        c[list]!.AsArray()[index] = null; // posições de antes: apaga depois
                    foreach (var list in new[] { "distributedLoads", "uniformLoads", "platePressures" })
                        if (c[list] is JsonArray a)
                            for (var i = a.Count - 1; i >= 0; i--)
                                if (a[i] is null)
                                    a.RemoveAt(i);
                }
            }
            try
            {
                return ModelFile.FromJson(root.ToJsonString());
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return null;
            }
        }

        if (With(keys) is { } all)
            return all;
        var kept = new List<string>();
        var result = m;
        foreach (var k in keys)
        {
            if (With(kept.Append(k)) is { } next)
            {
                kept.Add(k);
                result = next;
            }
            else
            {
                warnings.Add($"Conjunto {IfcNames.ModelSet}: \"{k}\" aponta para nó ou barra que não está no arquivo; ficou de fora.");
            }
        }

        return result;
    }

    /// <summary>Põe no modelo lido os dados gravados; texto que não lê vira aviso, sem derrubar a leitura.</summary>
    public static void Apply(string json, StructuralModel m, List<string> warnings)
    {
        StructuralModel s;
        try
        {
            s = ModelFile.FromJson(json);
        }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or FormatException or ArgumentException)
        {
            warnings.Add($"Conjunto {IfcNames.ModelSet}: dados do projeto não lidos ({e.Message}).");
            return;
        }

        m.Analysis = s.Analysis;
        m.Wind = s.Wind;
        m.NeighborBuildings = s.NeighborBuildings;
        m.WindTunnel = s.WindTunnel;
        m.LoadReductionFloors = s.LoadReductionFloors;
        m.ProfileDefinitions = s.ProfileDefinitions;
        m.SavedFixLevel = s.SavedFixLevel;
        m.Criteria = s.Criteria;
        m.Project = s.Project;
        foreach (var c in s.DesignCriteria)
            m.SetDesignCriterion(c);
        foreach (var l in s.Levels)
            m.AddLevel(l);
        foreach (var a in s.GridAxes)
            m.AddGridAxis(a);
    }
}
