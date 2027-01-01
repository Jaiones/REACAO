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
        Part(ExchangeParts.LoadPanels, m.LoadPanels.Count,
            carried.HasFlag(ExchangeParts.Loads) ? "pano(s) de carga (a carga deles vai repartida nas barras)" : "pano(s) de carga");
        Part(ExchangeParts.Shells, m.Shells.Count, "casca(s)");
        Left(m.Solids.Count, "sólido(s)");
        Left(m.Diaphragms.Count + m.EqualConstraints.Count + m.RigidBodies.Count, "vínculo(s) entre nós");
        Left(m.LoadGroups.Count, "grupo(s) de casos");
        Left(m.Foundations.Count, "fundação(ões)");
        Left(m.Stairs.Count, "escada(s)");
        Left(m.PileGroups.Count, "grupo(s) de estacas");
        Left(m.Connections.Count, "ligação(ões)");
        Left(m.Reinforcements.Count + m.SlabReinforcements.Count, "armadura(s) adotada(s)");
        Left(m.TimberBuiltUps.Count + m.TimberJoints.Count, "peça(s) composta(s) e ligação(ões) de madeira");
        Left(m.MemberGroups.Count + m.Pieces.Count + m.DeflectionGroups.Count + m.BracingPairs.Count, "grupo(s), peça(s) e par(es) de barras");
        Part(ExchangeParts.Settings, m.DesignCriteria.Count, "critério(s) de projeto");
        Left(m.SeismicCases.Count, "caso(s) sísmico(s)");
        Part(ExchangeParts.Settings, (m.Wind is null ? 0 : 1) + m.NeighborBuildings.Count + m.WindTunnel.Count + m.LoadReductionFloors.Count,
            "dado(s) de vento, vizinhança, túnel e redução de sobrecarga (os casos gerados vão como casos comuns)");
        Part(ExchangeParts.Settings, m.Analysis.ConstructionSequence ? 1 : 0, "opção de efeito construtivo");
        Part(ExchangeParts.Settings, (m.Analysis.RigidJoints ? 1 : 0) + (m.Analysis.FlexibleWideColumns ? 1 : 0), "opção(ões) do nó viga–pilar");
        if (carried.HasFlag(ExchangeParts.Settings))
            Left(m.Layers.Count + m.Views.Count + m.Underlays.Count, "camada(s), vista(s) e desenho(s) de fundo");
        else
            Left(m.Levels.Count + m.GridAxes.Count + m.Layers.Count + m.Views.Count + m.Underlays.Count,
                "nível(is), eixo(s), camada(s), vista(s) e desenho(s) de fundo");
        return left.Count == 0 ? null : $"Não exportados (ficam só no .reacao): {string.Join(", ", left)}.";
    }
}
