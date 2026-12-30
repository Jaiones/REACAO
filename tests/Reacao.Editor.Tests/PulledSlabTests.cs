using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Laje de 4 × 1 m, h = 10 cm, C25, presa pelos cantos de x = 0 e puxada nos de x = 4. fctd = 0,7·0,3·25^(2/3)/1,4 = 1,28 MPa
// (NBR 6118:2023, 8.2.5): a seção fissura com 128 kN/m. Com 200 kN em cada canto a média é 400 kN/m; com 10 kN, 20 kN/m.
public sealed class PulledSlabTests
{
    [Theory]
    [InlineData(200, true)]
    [InlineData(10, false)]
    public void Slab_pulled_in_its_plane_beyond_fctd_warns(double force, bool warns)
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 1, 3), new(0, 1, 3)], 0.10, Concrete.FromFck(25).ToCoreMaterial(), 0.25));
        var lc = new LoadCase("tração");
        foreach (var (id, x, y) in new[] { (1, 0.0, 0.0), (2, 0.0, 1.0), (3, 4.0, 0.0), (4, 4.0, 1.0) })
        {
            var n = m.AddNode(id, x, y, 3);
            m.AddSupport(new Support(n, [x == 0, true, true, false, false, false]));
            if (x > 0)
                lc.Add(new NodalLoad(n, Fx: force));
        }

        m.AddLoadCase(lc);
        m.AddCombination("ELU", (lc, 1.0));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        Assert.Contains(set.States, s => s.Name == "ELU" && s.State is not null);
        Assert.Equal(warns, set.Messages.Any(x => x.Code == "LAJE_TRACIONADA_NO_PLANO" && x.Entities.Contains(new EntityRef(EntityKind.Plate, 1))));
    }
}
