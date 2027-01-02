using Reacao.Core.Model;

namespace Reacao.Core.IO;

/// <summary>Partes do modelo que um formato de troca (IFC, CSV, DXF) pode levar além dos nós e das barras.</summary>
[Flags]
public enum ExchangeParts
{
    None = 0,
    Supports = 1,
    Loads = 2,
    Combinations = 4,
    Plates = 8,
    LoadPanels = 16,
    Shells = 32,

    /// <summary>Dados do projeto sem elemento: análise, vento, critérios, níveis e eixos (o IFC leva num conjunto próprio).</summary>
    Settings = 64,

    /// <summary>Fundações, escadas, ligações, grupos, armaduras, madeira, sismo, panos, camadas e vistas, pelos números de nós e barras (o IFC leva num conjunto próprio).</summary>
    Elements = 128,
}

/// <summary>
/// O aviso de exportação: o que o modelo tem e o formato de troca não leva, contado, para nada sumir em silêncio.
/// Fundações, ligações, armaduras, madeira, grupos, vento, sismo, critérios e o resto do .reacao não vão em nenhum.
/// </summary>
public static class ExchangeLosses
{
    /// <summary>"Não exportados (ficam só no .reacao): ..." ou nulo quando o formato leva tudo o que o modelo tem.</summary>
    public static string? Warning(StructuralModel m, ExchangeParts carried)
    {
        var left = new List<string>();
        void Left(int count, string what)
        {
            if (count > 0)
                left.Add($"{count} {what}");
        }

        void Part(ExchangeParts part, int count, string what)
        {
            if (!carried.HasFlag(part))
                Left(count, what);
        }

        Part(ExchangeParts.Supports, m.Supports.Count, "apoio(s)");
        Part(ExchangeParts.Loads, m.LoadCases.Count, "caso(s) de carga");
        Part(ExchangeParts.Combinations, m.Combinations.Count, "combinação(ões)");
        Part(ExchangeParts.Plates, m.Plates.Count, "placa(s)");
        if (!carried.HasFlag(ExchangeParts.Elements))
            Part(ExchangeParts.LoadPanels, m.LoadPanels.Count,
                carried.HasFlag(ExchangeParts.Loads) ? "pano(s) de carga (a carga deles vai repartida nas barras)" : "pano(s) de carga");
        if (carried.HasFlag(ExchangeParts.LoadPanels) && !carried.HasFlag(ExchangeParts.Elements))
            Left(m.LoadCases.Sum(c => c.PanelLoads.Count(l => l.Bands is not null)), "faixa(s) do vento em carga de pano (vai só o valor médio do pano)");
        Part(ExchangeParts.Shells, m.Shells.Count, "casca(s)");
        Left(m.Solids.Count, "sólido(s)");
        Left(m.Diaphragms.Count + m.EqualConstraints.Count + m.RigidBodies.Count, "vínculo(s) entre nós");
        if (!carried.HasFlag(ExchangeParts.Elements))
            left.AddRange(Elements(m, withPanels: false));
        Part(ExchangeParts.Settings, m.DesignCriteria.Count, "critério(s) de projeto");
        Part(ExchangeParts.Settings, (m.Wind is null ? 0 : 1) + m.NeighborBuildings.Count + m.WindTunnel.Count + m.LoadReductionFloors.Count,
            "dado(s) de vento, vizinhança, túnel e redução de sobrecarga (os casos gerados vão como casos comuns)");
        Part(ExchangeParts.Settings, m.Analysis.ConstructionSequence ? 1 : 0, "opção de efeito construtivo");
        Part(ExchangeParts.Settings, (m.Analysis.RigidJoints ? 1 : 0) + (m.Analysis.FlexibleWideColumns ? 1 : 0), "opção(ões) do nó viga–pilar");
        if (carried.HasFlag(ExchangeParts.Elements))
            Left(m.Underlays.Count, "desenho(s) de fundo");
        else if (carried.HasFlag(ExchangeParts.Settings))
            Left(m.Layers.Count + m.Views.Count + m.Underlays.Count, "camada(s), vista(s) e desenho(s) de fundo");
        else
            Left(m.Levels.Count + m.GridAxes.Count + m.Layers.Count + m.Views.Count + m.Underlays.Count,
                "nível(is), eixo(s), camada(s), vista(s) e desenho(s) de fundo");
        return left.Count == 0 ? null : $"Não exportados (ficam só no .reacao): {string.Join(", ", left)}.";
    }

    /// <summary>O que o IFC leva só para a volta ao Reação (<see cref="ExchangeParts.Elements"/>), contado; nulo quando não há.</summary>
    public static string? OnlyForReacao(StructuralModel m) =>
        Elements(m, withPanels: true).ToList() is { Count: > 0 } items
            ? $"Só o Reação lê de volta (conjunto Reacao_Model, que outros programas não leem): {string.Join(", ", items)}."
            : null;

    private static IEnumerable<string> Elements(StructuralModel m, bool withPanels)
    {
        (int Count, string What)[] items =
        [
            (withPanels ? m.LoadPanels.Count : 0, "pano(s) de carga (os outros programas recebem a carga repartida nas barras)"),
            (m.LoadGroups.Count, "grupo(s) de casos"),
            (m.Foundations.Count, "fundação(ões)"),
            (m.StripFootings.Count, "sapata(s) corrida(s)"),
            (m.Stairs.Count, "escada(s)"),
            (m.PileGroups.Count, "grupo(s) de estacas"),
            (m.Connections.Count, "ligação(ões)"),
            (m.Reinforcements.Count + m.SlabReinforcements.Count, "armadura(s) adotada(s)"),
            (m.TimberBuiltUps.Count + m.TimberJoints.Count, "peça(s) composta(s) e ligação(ões) de madeira"),
            (m.MemberGroups.Count + m.Pieces.Count + m.DeflectionGroups.Count + m.BracingPairs.Count, "grupo(s), peça(s) e par(es) de barras"),
            (m.SeismicCases.Count, "caso(s) sísmico(s)"),
        ];
        return items.Where(x => x.Count > 0).Select(x => $"{x.Count} {x.What}");
    }
}
