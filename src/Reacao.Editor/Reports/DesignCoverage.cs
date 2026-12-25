using Reacao.Codes.Concrete;

namespace Reacao.Editor.Reports;

/// <summary>
/// O que as verificações das barras não cobrem num modelo, para o assistente (reacao_verificacoes) e o memorial dizerem
/// isso junto do "atende" (varredura de omissões silenciosas, 22/12).
/// </summary>
public static class DesignCoverage
{
    /// <summary>
    /// O que o modelo tem e as verificações de barras não cobrem, para que "todas as barras atendem" não seja lido como "o
    /// projeto atende": lajes e paredes, apoios sem fundação gravada e nós de aço sem ligação gravada. Com
    /// <paramref name="slabsChecked"/> (a tela e o memorial, que verificam as lajes na aba e no capítulo próprios), as lajes
    /// ficam fora da lista.
    /// </summary>
    public static IReadOnlyList<string> Outside(Core.Model.StructuralModel model, bool slabsChecked = false)
    {
        var list = new List<string>();
        var slabs = model.Plates.Count(p => p.Kind == Core.Model.PlateKind.Slab);
        if (slabs > 0 && !slabsChecked)
            list.Add($"{slabs} laje(s): flexão e punção pela NBR 6118 em reacao_concreto (só lajes maciças de concreto).");
        var walls = model.Plates.Count(p => p.Kind == Core.Model.PlateKind.Wall);
        if (walls > 0)
            list.Add($"{walls} parede(s): sem verificação de norma no Reação; confira à parte.");
        var founded = model.Foundations.SelectMany(f => f.Columns).Select(c => c.Node).ToHashSet();
        var bare = model.Supports.Count(s => !founded.Contains(s.Node.Id));
        if (bare > 0)
            list.Add($"{bare} apoio(s) sem fundação gravada: as fundações não foram verificadas (proposta fundacao e reacao_fundacoes).");
        // Aço como em Design: o que não é concreto nem madeira.
        var steel = model.Members.Where(m => !ConcreteMemberDesigner.IsConcrete(m.Material) && m.Material.Kind != Core.Model.MaterialKind.Timber).ToList();
        var joined = model.Connections.Select(c => c.Node).ToHashSet();
        var ends = steel.SelectMany(m => new[] { m.Start.Id, m.End.Id }).GroupBy(n => n).ToList();
        var joints = ends.Count(g => g.Count() > 1 && !joined.Contains(g.Key));
        if (joints > 0)
            list.Add($"{joints} nó(s) com duas ou mais barras de aço sem ligação gravada: as ligações não foram verificadas (gerar_ligacoes e reacao_ligacoes).");
        var supported = model.Supports.Select(s => s.Node.Id).ToHashSet();
        var bases = ends.Count(g => supported.Contains(g.Key) && !joined.Contains(g.Key));
        if (bases > 0)
            list.Add($"{bases} base(s) de barra de aço no apoio sem ligação gravada: placas de base e chumbadores não foram verificados (gerar_ligacoes e reacao_ligacoes).");
        return list;
    }
}
