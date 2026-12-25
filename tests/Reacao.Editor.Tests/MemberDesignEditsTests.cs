using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Projeto da barra e disposição pela tela (ADR 0030, formato 7 da ADR 0050). Só dados; a norma usa na v0.4.</summary>
public sealed class MemberDesignEditsTests
{
    private static DocumentHistory Portico() => new(ModelBridge.FromModel(SampleModels.Frame()));

    private static (MemberDesign, SectionPlacement) Pair(MemberDesign d, SectionPlacement? p = null) => (d, p ?? new SectionPlacement());

    [Fact]
    public void Design_goes_to_the_members_and_back_to_default()
    {
        var h = Portico();
        var design = MemberDesign.Default with
        {
            Role = MemberRole.Column,
            BucklingY = BucklingAxis.WithFactor(0.7),
            LateralBuckling = new LateralBuckling { Top = new FlangeBracing { BracePositions = [1.5] } },
            Deflection = new DeflectionLimits { Total = new DeflectionLimit(250) },
        };
        Assert.True(h.Execute(MemberDesignEdits.Set(new Dictionary<int, (MemberDesign, SectionPlacement)> { [1] = Pair(design), [3] = Pair(design) })));
        Assert.Equal(design, h.Current.Members[1].Design);
        Assert.Null(h.Current.Members[2].Design);
        Assert.Equal(design, ModelBridge.ToModel(h.Current).Members.First(m => m.Id == 3).Design);

        // De volta ao padrão: o núcleo grava nulo.
        h.Execute(MemberDesignEdits.Set(new Dictionary<int, (MemberDesign, SectionPlacement)> { [1] = Pair(MemberDesign.Default) }));
        Assert.Null(h.Current.Members[1].Design);
        h.Undo();
        Assert.Equal(design, h.Current.Members[1].Design);
    }

    [Fact]
    public void Core_rules_refuse_bad_values_with_the_member_number()
    {
        var h = Portico();
        var both = MemberDesign.Default with { BucklingZ = new BucklingAxis { Factor = 1, Length = 3 } };
        var outside = MemberDesign.Default with { LateralBuckling = new LateralBuckling { Bottom = new FlangeBracing { BracePositions = [9] } } };
        var p = MemberDesignEdits.Problems(h.Current, new Dictionary<int, (MemberDesign, SectionPlacement)> { [1] = Pair(both), [2] = Pair(outside) });
        Assert.Equal(2, p.Count);
        Assert.StartsWith("Barra 1: Flambagem em z", p[0], StringComparison.Ordinal);
        Assert.StartsWith("Barra 2: Mesa inferior", p[1], StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => h.Execute(MemberDesignEdits.Set(new Dictionary<int, (MemberDesign, SectionPlacement)> { [1] = Pair(both) })));
    }

    [Fact]
    public void Travamento_da_peca_e_medido_ao_longo_dela()
    {
        var model = new Reacao.Core.Model.StructuralModel();
        var (a, b, c) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0), model.AddNode(3, 6, 0, 0));
        var (section, steel) = (new Section("S", 0.01, 1e-5, 1e-5, 1e-7), new Material("aço", 200e6, 0, 77e6));
        model.AddMember(new Member(1, a, b, section, steel));
        model.AddMember(new Member(2, b, c, section, steel));
        var changes = new Dictionary<int, (MemberDesign, SectionPlacement)>
        {
            [1] = Pair(MemberDesign.Default with { LateralBuckling = new LateralBuckling { Top = new FlangeBracing { BracePositions = [5] } } }),
        };
        Assert.Single(MemberDesignEdits.Problems(ModelBridge.FromModel(model), changes));
        model.SetPiece(new MemberPiece("V1", [1, 2]));
        Assert.Empty(MemberDesignEdits.Problems(ModelBridge.FromModel(model), changes)); // 5 m fica fora da barra 1 e dentro da peça de 6 m
    }

    [Fact]
    public void Insertion_point_takes_the_catalog_outline_as_section_bounds()
    {
        var h = Portico();
        var bounds = MemberDesignEdits.BoundsOf(h.Current.Members[2].Section);
        Assert.NotNull(bounds);
        // W 310 x 32,7: d = 313 mm, bf = 102 mm (catálogo); o contorno é centrado no centroide.
        Assert.Equal(0.313, bounds!.ZMax - bounds.ZMin, 3);
        Assert.Equal(0.102, bounds.YMax - bounds.YMin, 3);

        var top = new SectionPlacement { Point = InsertionPoint.TopCenter, AffectsAnalysis = true };
        Assert.True(h.Execute(MemberDesignEdits.Set(new Dictionary<int, (MemberDesign, SectionPlacement)> { [2] = Pair(MemberDesign.Default, top) })));
        var m = h.Current.Members[2];
        Assert.Equal(top, m.Placement);
        Assert.Equal(bounds, m.Section.Bounds);
        // Viga pendurada pelo topo: o eixo fica meia altura abaixo da linha dos nós.
        var (start, _) = m.Placement!.AxisOffsets(m, m.Section.Bounds);
        Assert.Equal(-bounds.ZMax, start.Z, 6);
    }
}
