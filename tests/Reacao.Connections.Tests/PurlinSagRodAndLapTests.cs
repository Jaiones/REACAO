using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Terça formada a frio com corrente e transpasse lidos das ligações gravadas (galpão IBLab da v1.0, 26/12/2026).
/// </summary>
public class PurlinSagRodAndLapTests
{
    private static readonly Material Steel = SteelGrades.MR250.ToCoreMaterial();

    private sealed class Moment(double v, double m) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU1", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, 0, v, 0.2, 0, m, m), new SectionForces(1, 0, -v, -0.2, 0, m, m)];
    }

    private sealed class Compression(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId <= 2 ? [new(0, n, 0, 0, 0, 0, 0), new(2.5, n, 0, 0, 0, 0, 0)] : [new(0, 0, 0, 0, 0, 0, 0), new(1, 0, 0, 0, 0, 0, 0)];
    }

    /// <summary>
    /// Ue 200 × 75 × 20 × 2,00 em peça de 5 m com corrente no meio e sem K·L informado: a corrente trava a mesa
    /// superior, e o K·L do eixo fraco é o trecho entre travamentos (decisão do João, 22/12/2026), 2,5 m. A esbeltez
    /// (NBR 14762, 9.7.4) cai à metade da que se tem sem a ligação: KL/r é linear em L.
    /// </summary>
    [Fact]
    public void Corrente_gravada_trava_a_terca_no_eixo_fraco()
    {
        static StructuralModel Shed(MemberDesign role)
        {
            var model = new StructuralModel();
            var ue = ProfileCatalogs.FindAll("Ue 200 x 75 x 20 x 2,00").First(p => p.Designation == "Ue 200 x 75 x 20 x 2,00").ToCoreSection();
            var mid = model.AddNode(2, 0, 2.5, 6);
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 6), mid, ue, Steel) { Design = role });
            model.AddMember(new Member(2, mid, model.AddNode(3, 0, 5, 6), ue, Steel) { Design = role });
            model.SetPiece(new MemberPiece("Terça", [1, 2]));
            var rod = new Section("Redondo 9,53", 7.1e-5, 4e-10, 4e-10, 8e-10);
            model.AddMember(new Member(3, mid, model.AddNode(4, 1.5, 2.5, 6), rod, Steel));
            model.Connections = [new GenericConnection(1, 2, 1, 3, SupportFace.ColumnWeb, [new HoleOperation(1, -1, 0, 0, 0.011)], [2]) { Template = nameof(PurlinTemplates.SagRod) }];
            return model;
        }

        var forces = new Compression(-5);
        var ct = TestContext.Current.CancellationToken;
        var role = new MemberDesign { Role = MemberRole.Purlin };
        var model = Shed(role);
        var with = new SteelMemberDesigner(new ConnectionNetSections(model)).Check(model, forces, [1], ct).Single();
        var without = new SteelMemberDesigner().Check(model, forces, [1], ct).Single();

        Assert.Contains(with.Notes, n => n.Id == "CORRENTES");
        double U(MemberCheckResult r) => r.Checks.Single(c => c.Id == "nbr14762.esbeltez.compressao").Utilization;
        Assert.Equal(U(without) / 2, U(with), 6);

        // K·L informado vence: a corrente não muda nada.
        var typedModel = Shed(role with { BucklingZ = BucklingAxis.WithLength(5) });
        var typed = new SteelMemberDesigner(new ConnectionNetSections(typedModel)).Check(typedModel, forces, [1], ct).Single();
        Assert.DoesNotContain(typed.Notes, n => n.Id == "CORRENTES");
        Assert.Equal(U(without), U(typed), 6);
    }

    /// <summary>
    /// No transpasse a força passa de uma terça à outra pelas linhas de parafusos ao longo dele, com só a alma ligada:
    /// NBR 14762:2010, 9.6.2, perfis com ligações parafusadas, C_t = 1 − 1,2·x/L (até 0,9), com L entre as linhas das
    /// pontas do transpasse e x do centroide ao plano da alma. Antes valia a fórmula de parafusos numa seção só, com g na
    /// largura desenvolvida do perfil (C_t ≈ 0,09 na Ue 200 do galpão IBLab).
    /// </summary>
    [Fact]
    public void Transpasse_usa_o_comprimento_da_ligacao_no_ct()
    {
        var model = new StructuralModel();
        var rafter = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var purlin = ProfileCatalogs.FindAll("Ue 200 x 75 x 20 x 2,00").First(p => p.Designation == "Ue 200 x 75 x 20 x 2,00").ToCoreSection();
        var mid = model.AddNode(2, 3, 0, 4);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, rafter, Steel));
        var role = new MemberDesign { Role = MemberRole.Purlin };
        model.AddMember(new Member(3, model.AddNode(4, 3, -5, 4), mid, purlin, Steel) { Design = role });
        model.AddMember(new Member(4, mid, model.AddNode(5, 3, 5, 4), purlin, Steel) { Design = role });
        var c = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), new Moment(3, 2)).Connections));
        model.Connections = [c];
        var lap = PurlinTemplates.ReadLap(model, c)!.Value;

        var data = new ConnectionNetSections(model).At(3, atStart: false)!;
        var l = lap.Lap - 2 * lap.Cleat.EndDistance;
        Assert.Equal(l, data.ConnectionLength!.Value, 9);
        var (_, ct) = data.ColdFormed(purlin.Area, 0.002, angle: false);
        Assert.Equal(Math.Min(0.9, 1 - 1.2 * lap.Section.Eccentricity / l), ct, 9);
        Assert.True(ct >= 0.4, $"C_t = {ct}");
    }
}
