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
    public static string? Write(StructuralModel m)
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
