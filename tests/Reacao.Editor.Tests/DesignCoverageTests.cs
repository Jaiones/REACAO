using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

public class DesignCoverageTests
{
    [Fact]
    public void Barra_continua_dividida_no_no_nao_conta_como_no_sem_ligacao()
    {
        // Galpão da v1 (26/12): 280 nós "sem ligação", a maioria banzos e terças divididos onde chega a corrente ou nada.
        // Viga reta dividida em 2 (nó 2, mesma seção) não pede ligação; o encontro com o pilar no nó 3 pede.
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var w = new Section("W 200 x 26,6", 0.0034, 2.6e-5, 3.3e-6, 6.6e-8);
        var n1 = model.AddNode(1, 0, 0, 3);
        var n2 = model.AddNode(2, 3, 0, 3);
        var n3 = model.AddNode(3, 6, 0, 3);
        model.AddMember(new Member(1, n1, n2, w, steel));
        model.AddMember(new Member(2, n2, n3, w, steel));
        model.AddMember(new Member(3, model.AddNode(4, 6, 0, 0), n3, w, steel));

        Assert.Contains(DesignCoverage.Outside(model), f => f.StartsWith("1 nó(s) com duas ou mais barras", StringComparison.Ordinal));
    }
}
