using Reacao.Core.Model;
using Reacao.Core.Validation;

namespace Reacao.Solver.Tests;

/// <summary>
/// Viga apoiada no meio de outra, num nó que a de apoio não tem: com laje em qualquer lugar do projeto, o cálculo divide a
/// viga de apoio no nó (AnalysisModel.SplitMembers) e as duas se ligam, então PARTE_SEM_APOIO não pode sair. Sem laje, a viga
/// apoiada fica mesmo solta e o aviso continua.
/// </summary>
public class UnsupportedPartWithSlabTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Node_on_a_beam_counts_as_tied_when_there_is_a_slab(bool slab, bool expected)
    {
        var c = new Material("C30", 30e6, 25, 12.5e6) { Kind = MaterialKind.CastInPlaceConcrete };
        var s = new Section("S", 0.12, 1e-3, 1e-3, 1e-4);
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 8, 0, 0));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        model.AddMember(new Member(1, a, b, s, c));
        model.AddMember(new Member(2, model.AddNode(3, 4, 0, 0), model.AddNode(4, 4, 6, 0), s, c)); // nasce no meio da barra 1
        if (slab)
            model.SetPlate(new Plate(1, [new(20, 0, 0), new(24, 0, 0), new(24, 4, 0), new(20, 4, 0)], 0.12, c, 0.5));
        Assert.Equal(expected, ModelValidator.Validate(model).Any(i => i.Diagnostic.Code == "PARTE_SEM_APOIO"));
    }
}
