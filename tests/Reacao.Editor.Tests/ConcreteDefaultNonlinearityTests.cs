using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// 15.7.3 da NBR 6118:2023 por padrão no que nasce no modelo: 0,8·EcIc no pilar, 0,4 na viga e 0,3 na laje.
public sealed class ConcreteDefaultNonlinearityTests
{
    private static readonly Material C25 = new("C25", 24_150_000, 25, 10_062_500) { Kind = MaterialKind.CastInPlaceConcrete };
    private static readonly Section Rect = new("20x50", 0.1, 0.1 * 0.25 / 12, 0.1 * 0.04 / 12, 1e-3);

    private static ModelDocument Column(ModelDocument d) =>
        DrawEdits.AddMember(new Vec3(0, 0, 0), new Vec3(0, 0, 3), Rect, C25, role: MemberRole.Column).Apply(d);

    [Fact]
    public void New_project_gets_the_factors_on_columns_beams_and_slabs()
    {
        var d = Column(ModelDocument.Empty());
        d = DrawEdits.AddMember(new Vec3(0, 0, 3), new Vec3(5, 0, 3), Rect, C25, role: MemberRole.Beam).Apply(d);
        d = PlateEdits.AddPlate([new Vec3(0, 0, 3), new Vec3(5, 0, 3), new Vec3(5, 4, 3), new Vec3(0, 4, 3)], new PlateSpec(0.10, C25, 0.5)).Apply(d);

        Assert.Equal((0.8, 0.8), (d.Members[1].Modifiers!.BendingY, d.Members[1].Modifiers!.BendingZ));
        Assert.Equal(0.4, d.Members[2].Modifiers!.BendingY);
        Assert.Equal(ConcreteSettingsEdits.SlabFactor, d.Plates.Values.Single().StiffnessFactor);
        Assert.True(ConcreteSettingsEdits.HasPhysicalNonlinearity(d));
    }

    [Fact]
    public void Typed_factors_are_read_back_and_inherited_by_new_pieces()
    {
        // NBR 6118:2023, 15.7.3: 0,5 na viga com As' = As é o maior aceito; 0,9 no pilar não é.
        var d = DrawEdits.AddMember(new Vec3(0, 0, 3), new Vec3(5, 0, 3), Rect, C25, role: MemberRole.Beam).Apply(Column(ModelDocument.Empty()));
        d = ConcreteSettingsEdits.SetPhysicalNonlinearity(true, new(Beam: 0.5, Column: 0.7)).Apply(d);
        Assert.Equal(new ConcreteStiffness(0.5, 0.7), ConcreteSettingsEdits.Stiffness(d));
        Assert.True(ConcreteSettingsEdits.HasPhysicalNonlinearity(d));
        d = DrawEdits.AddMember(new Vec3(5, 0, 3), new Vec3(9, 0, 3), Rect, C25, role: MemberRole.Beam).Apply(d);
        Assert.Equal(StiffnessModifiers.Bending(0.5), d.Members[3].Modifiers);

        var stiff = ConcreteSettingsEdits.SetPhysicalNonlinearity(true, new(Column: 0.9)).Apply(d);
        Assert.False(ConcreteSettingsEdits.HasPhysicalNonlinearity(stiff));
        Assert.NotNull(Reacao.Editor.Results.AnalysisRunner.MissingPhysicalNonlinearity(stiff));
        // Peças do mesmo tipo com fatores diferentes: não há um fator do projeto.
        Assert.Null(ConcreteSettingsEdits.Stiffness(d with { Members = d.Members.SetItem(3, d.Members[3].WithModifiers(StiffnessModifiers.Bending(0.3))) }));
    }

    [Fact]
    public void Old_model_with_an_unfactored_concrete_piece_stays_as_it_is()
    {
        var old = Column(ModelDocument.Empty());
        old = old with { Members = old.Members.SetItem(1, old.Members[1].WithModifiers(null)) };
        var d = DrawEdits.AddMember(new Vec3(0, 0, 3), new Vec3(5, 0, 3), Rect, C25, role: MemberRole.Beam).Apply(old);
        Assert.Null(d.Members[2].Modifiers);
    }

    [Fact]
    public void New_beam_follows_the_reduced_torsion_of_the_others()
    {
        var d = DrawEdits.AddMember(new Vec3(0, 0, 3), new Vec3(5, 0, 3), Rect, C25, role: MemberRole.Beam).Apply(Column(ModelDocument.Empty()));
        Assert.Equal(1, d.Members[2].Modifiers!.Torsion);
        d = ConcreteSettingsEdits.SetReducedBeamTorsion(true).Apply(d);
        d = DrawEdits.AddMember(new Vec3(5, 0, 3), new Vec3(9, 0, 3), Rect, C25, role: MemberRole.Beam).Apply(d);
        Assert.Equal(new StiffnessModifiers(BendingY: 0.4, BendingZ: 0.4, Torsion: 0.15), d.Members[3].Modifiers);
        Assert.Equal(1, d.Members[1].Modifiers!.Torsion);
    }

    [Fact]
    public void Steel_and_generic_members_are_left_alone()
    {
        var steel = C25 with { Name = "A572", Kind = MaterialKind.Steel };
        var d = DrawEdits.AddMember(new Vec3(0, 0, 0), new Vec3(0, 0, 3), Rect, steel, role: MemberRole.Column).Apply(ModelDocument.Empty());
        d = DrawEdits.AddMember(new Vec3(0, 0, 3), new Vec3(5, 0, 3), Rect, C25).Apply(d);
        Assert.All(d.Members.Values, m => Assert.Null(m.Modifiers));
    }

    // El Debs, Concreto pré-moldado, 2000, 3.7: pilar engastado na base com vigas articuladas, 0,4·EI.
    [Fact]
    public void Columns_that_only_take_pinned_beams_ask_for_the_cantilever_factor()
    {
        var d = Column(ModelDocument.Empty());
        d = DrawEdits.AddMember(new Vec3(6, 0, 0), new Vec3(6, 0, 3), Rect, C25, role: MemberRole.Column).Apply(d);
        d = DrawEdits.AddMember(new Vec3(0, 0, 3), new Vec3(6, 0, 3), Rect, C25, role: MemberRole.Beam).Apply(d);
        Assert.Null(Reacao.Editor.Results.AnalysisRunner.CantileverColumns(d));

        var pinned = d with { Members = d.Members.SetItem(3, d.Members[3].WithConnections(EndConnection.Pinned, EndConnection.Pinned)) };
        var notice = Reacao.Editor.Results.AnalysisRunner.CantileverColumns(pinned)!;
        Assert.Equal("PILAR_EM_BALANCO_RIGIDEZ", notice.Code);
        Assert.Equal([1, 2], notice.Entities.Select(e => e.Number));

        // Engastada num dos pilares: só o outro. Com 0,4 ou com contraventamento, nada.
        var half = d with { Members = d.Members.SetItem(3, d.Members[3].WithConnections(EndConnection.Pinned, EndConnection.Rigid)) };
        Assert.Equal([1], Reacao.Editor.Results.AnalysisRunner.CantileverColumns(half)!.Entities.Select(e => e.Number));
        Assert.Null(Reacao.Editor.Results.AnalysisRunner.CantileverColumns(ConcreteSettingsEdits.SetPhysicalNonlinearity(true, new(Column: 0.4)).Apply(pinned)));
        var braced = DrawEdits.AddMember(new Vec3(0, 0, 0), new Vec3(6, 0, 3), Rect, C25, role: MemberRole.Brace).Apply(pinned);
        Assert.Null(Reacao.Editor.Results.AnalysisRunner.CantileverColumns(braced));

        // Uma direção por vez: pórtico engastado em X e vigas rotuladas em Y; o contraventamento em X não trava Y.
        var frame = d;
        foreach (var x in new[] { 0.0, 6 })
        {
            frame = DrawEdits.AddMember(new Vec3(x, 5, 0), new Vec3(x, 5, 3), Rect, C25, role: MemberRole.Column).Apply(frame);
            frame = DrawEdits.AddMember(new Vec3(x, 0, 3), new Vec3(x, 5, 3), Rect, C25, role: MemberRole.Beam).Apply(frame);
            var id = frame.Members.Keys.Max();
            frame = frame with { Members = frame.Members.SetItem(id, frame.Members[id].WithConnections(EndConnection.Pinned, EndConnection.Pinned)) };
        }

        Assert.Equal(4, Reacao.Editor.Results.AnalysisRunner.CantileverColumns(frame)!.Entities.Count);
        var inX = DrawEdits.AddMember(new Vec3(0, 0, 0), new Vec3(6, 0, 3), Rect, C25, role: MemberRole.Brace).Apply(frame);
        Assert.Equal(4, Reacao.Editor.Results.AnalysisRunner.CantileverColumns(inX)!.Entities.Count);
        var inY = DrawEdits.AddMember(new Vec3(0, 0, 0), new Vec3(0, 5, 3), Rect, C25, role: MemberRole.Brace).Apply(frame);
        Assert.Null(Reacao.Editor.Results.AnalysisRunner.CantileverColumns(inY));
    }
}
