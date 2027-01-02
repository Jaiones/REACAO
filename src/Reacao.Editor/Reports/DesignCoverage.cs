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
    /// projeto atende": lajes, paredes, apoios sem fundação gravada e nós de aço sem ligação gravada. Com
    /// <paramref name="slabsChecked"/> (a tela e o memorial, que verificam as lajes na aba e no capítulo próprios), as lajes
    /// ficam fora da lista.
    /// </summary>
    public static IReadOnlyList<string> Outside(Core.Model.StructuralModel model, bool slabsChecked = false)
    {
        var list = new List<string>();
        var slabs = model.Plates.Count(p => p.Kind == Core.Model.PlateKind.Slab);
        if (slabs > 0 && !slabsChecked)
            list.Add($"{slabs} laje(s): flexão e punção pela NBR 6118 em reacao_concreto (maciças, nervuradas, treliçadas e protendidas; steel deck também).");
        var checkedWalls = model.Plates.Count(Results.SlabChecks.IsConcreteWall);
        if (checkedWalls > 0 && !slabsChecked)
            list.Add($"{checkedWalls} parede(s) de concreto: armadura pela NBR 6118 em reacao_concreto.");
        if (checkedWalls > 0)
            list.Add($"{checkedWalls} parede(s) de concreto: barras fora das folhas do Revit.");
        var walls = model.Plates.Count(p => p.Kind == Core.Model.PlateKind.Wall) - checkedWalls;
        if (walls > 0)
            list.Add($"{walls} parede(s): sem verificação de norma no Reação; confira à parte.");
        foreach (var s in model.Stairs)
        {
            var loads = model.LoadCases.SelectMany(c => c.StairLoads).Where(l => l.Stair == s.Id).ToList();
            if (loads.All(l => l.Dead == 0) || s.Live > 0 && loads.All(l => l.Live == 0))
                list.Add($"Escada {s.Id}: a carga {(loads.All(l => l.Dead == 0) ? "permanente" : "de uso")} dela não está em nenhum caso; as vigas foram calculadas sem ela.");
        }

        var founded = model.Foundations.SelectMany(f => f.Columns).Select(c => c.Node).Concat(Results.StripFootingChecks.FoundedNodes(model).Keys).ToHashSet();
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
            list.Add($"{bases} base(s) de barra de aço no apoio sem ligação gravada: placas de base e chumbadores ficam fora do projeto; a verificação que aparece delas é só o pré-dimensionamento que o programa faria, sem nada gravado (gerar_ligacoes e reacao_ligacoes).");
        // Viga mista com fôrma de aço no critério e nenhuma laje steel deck lançada (o prédio da galeria): a laje só existe
        // como mesa da viga, e o "atende" das vigas não diz nada da fôrma nem da laje entre elas.
        if (model.Plates.All(p => p.System?.Type != Core.Model.SlabType.SteelDeck)
            && model.DesignCriteria.Any(c => c.Options?.GetValueOrDefault(Codes.Design.CompositeBeamKeys.FormHeight) is { } h
                && double.TryParse(h, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hf) && hf > 0))
            list.Add("Laje mista de steel deck: entra só como mesa das vigas mistas (Anexo L da NBR 8800); a fôrma na concretagem e a laje mista entre as vigas (Anexo Q) não estão no modelo e não foram verificadas. Lance a laje steel deck para verificá-las.");
        list.AddRange(ConcreteOptional(model).NotChecked);
        return list;
    }

    /// <summary>
    /// Verificações de concreto que só saem com um dado do critério (TRRF e frequência crítica do piso): o que fica sem
    /// verificar por falta dele e, com o TRRF, a edição da norma usada (nula sem ele).
    /// </summary>
    public static (IReadOnlyList<string> NotChecked, string? FireEdition) ConcreteOptional(Core.Model.StructuralModel model)
    {
        // Critério ilegível já sai como erro de cada peça; aqui conta como sem o dado.
        static ConcreteCriteria? Read(Func<ConcreteCriteria> criteria)
        {
            try { return criteria(); }
            catch (FormatException) { return null; }
        }

        var members = model.Members.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material)).Select(m => Read(() => ConcreteCriteria.For(model, m))).ToList();
        var slabs = model.Plates.Where(p => p.Kind == Core.Model.PlateKind.Slab && ConcreteMemberDesigner.IsConcrete(p.Material))
            .Select(p => Read(() => ConcreteCriteria.ForSlab(model, p))).ToList();
        var walls = model.Plates.Where(Results.SlabChecks.IsConcreteWall).Select(_ => Read(() => ConcreteCriteria.ForWalls(model))).ToList();
        var all = members.Concat(slabs).Concat(walls).ToList();
        var list = new List<string>();
        if (all.Count(c => c?.FireMinutes is null) is > 0 and var cold)
            list.Add($"{cold} viga(s), pilar(es){(walls.Count > 0 ? ", laje(s) e parede(s)" : " e laje(s)")} de concreto: situação de incêndio não verificada (NBR 15200), sem o tempo exigido (TRRF) nas configurações do concreto.");
        if (slabs.Count(c => c?.FloorFrequency is null) is > 0 and var still)
            list.Add($"{still} laje(s) de concreto: vibração do piso não verificada (NBR 6118, 23.3), sem a frequência crítica do uso nas configurações do concreto.");
        return (list, all.Any(c => c?.FireMinutes is not null)
            ? "Situação de incêndio do concreto verificada pela ABNT NBR 15200:2024." : null);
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
