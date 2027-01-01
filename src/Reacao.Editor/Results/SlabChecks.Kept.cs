using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Reacao.Core.Model;

namespace Reacao.Editor.Results;

public static partial class SlabChecks
{
    /// <summary>
    /// Contas pesadas das lajes, guardadas enquanto o cálculo e o documento existem: a tela, o memorial e a lista de ferros pedem as mesmas
    /// de três a cinco vezes cada um. Documento mudado no lugar (barra, laje, critério ou armadura) refaz tudo.
    /// </summary>
    private sealed class KeptChecks(object?[] stamp)
    {
        public object?[] Stamp { get; } = stamp;

        public ConcurrentDictionary<object, Lazy<object>> Items { get; } = new();
    }

    private static readonly ConditionalWeakTable<ResultSet, ConditionalWeakTable<StructuralModel, KeptChecks>> Memory = [];

    private static T Keep<T>(StructuralModel document, ResultSet set, object key, Func<T> make) where T : notnull
    {
        object?[] stamp = [.. document.Members, .. document.Plates, .. document.Supports, .. document.DesignCriteria, .. document.DeflectionGroups, .. document.Pieces, .. document.Combinations,
            document.Criteria, document.Reinforcements, document.SlabReinforcements, document.Foundations];
        var byModel = Memory.GetOrCreateValue(set);
        KeptChecks? kept;
        lock (byModel)
        {
            if (!byModel.TryGetValue(document, out kept) || !kept.Stamp.SequenceEqual(stamp, ReferenceEqualityComparer.Instance))
                byModel.AddOrUpdate(document, kept = new KeptChecks(stamp));
        }

        var item = kept.Items.GetOrAdd(key, _ => new Lazy<object>(() => make()));
        try
        {
            return (T)item.Value;
        }
        catch
        {
            kept.Items.TryRemove(new(key, item)); // falta de memória ou cancelamento não ficam guardados
            throw;
        }
    }
}
