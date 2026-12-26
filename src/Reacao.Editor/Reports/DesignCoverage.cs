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
        // Barra contínua dividida no nó (mesma seção, reta) é uma linha só: nó de duas linhas ou mais é que pede ligação.
        var byId = model.Nodes.ToDictionary(n => n.Id);
        var joints = ends.Count(g => g.Count() > 1 && !joined.Contains(g.Key) && Lines(steel, byId[g.Key]) > 1);
        if (joints > 0)
            list.Add($"{joints} nó(s) com duas ou mais barras de aço sem ligação gravada: as ligações não foram verificadas (gerar_ligacoes e reacao_ligacoes).");
        var supported = model.Supports.Select(s => s.Node.Id).ToHashSet();
        var bases = ends.Count(g => supported.Contains(g.Key) && !joined.Contains(g.Key));
        if (bases > 0)
            list.Add($"{bases} base(s) de barra de aço no apoio sem ligação gravada: placas de base e chumbadores não foram verificados (gerar_ligacoes e reacao_ligacoes).");
        return list;
    }

    // Linhas de barras de aço no nó: duas pontas retas e opostas, com a mesma seção, contam como uma.
    private static int Lines(IReadOnlyList<Core.Model.Member> steel, Core.Model.Node node)
    {
        var at = steel.Where(m => m.Start.Id == node.Id || m.End.Id == node.Id)
            .Select(m => (m.Section.Name, Dir: Away(m.Start.Id == node.Id ? m.End : m.Start, node))).ToList();
        var used = new bool[at.Count];
        var lines = 0;
        for (var i = 0; i < at.Count; i++)
        {
            if (used[i]) continue;
            used[i] = true;
            lines++;
            var j = Enumerable.Range(i + 1, at.Count - i - 1).FirstOrDefault(k => !used[k] && at[k].Name == at[i].Name
                && at[k].Dir.X * at[i].Dir.X + at[k].Dir.Y * at[i].Dir.Y + at[k].Dir.Z * at[i].Dir.Z < -0.999, -1);
            if (j > 0) used[j] = true;
        }

        return lines;
    }

    private static (double X, double Y, double Z) Away(Core.Model.Node to, Core.Model.Node from)
    {
        var (x, y, z) = (to.X - from.X, to.Y - from.Y, to.Z - from.Z);
        var l = Math.Sqrt(x * x + y * y + z * z);
        return l > 0 ? (x / l, y / l, z / l) : (0, 0, 0);
    }
}
