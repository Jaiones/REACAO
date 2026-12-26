using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Situações de obra que as contas simples não cobrem: viga apoiada em viga (armadura de suspensão, ABNT NBR 6118:2023,
/// 18.3.6, com As,susp = Rd·(h1/h2)/fyd de Leonhardt e Mönnig, Construções de Concreto, v. 3, Interciência, 1978, e
/// Celestino e Horowitz, Rev. IBRACON Estrut. Mater., v. 16, n. 1, 2023, eq. 3) e pilar que nasce em viga (ancoragem
/// das barras do pilar na viga, 9.4.2.4). Antes, o programa se calava nos dois casos.
/// </summary>
public sealed class IndirectSupportTests
{
    [Fact]
    public void Beam_on_beam_gets_hanger_steel_and_column_on_beam_gets_its_anchorage()
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var bm = new RectangleSection(0.20, 0.50).ToCoreSection();
        var sec = new RectangleSection(0.15, 0.40).ToCoreSection();
        var col = new RectangleSection(0.20, 0.30).ToCoreSection();
        MemberDesign B() => new() { Role = MemberRole.Beam };
        // V1 0..6 em x (apoios nas pontas, pilar curto), V2 apoiada no meio de V1 (x=3), vão 4 em y, outra ponta apoiada.
        var a = m.AddNode(1, 0, 0, 3); var mid = m.AddNode(2, 3, 0, 3); var b = m.AddNode(3, 6, 0, 3); var c = m.AddNode(4, 3, 4, 3);
        m.AddSupport(new Support(a, [true, true, true, true, false, false])); m.AddSupport(new Support(b, [false, true, true, false, false, false])); m.AddSupport(new Support(c, [true, true, true, false, false, false]));
        m.AddMember(new Member(1, a, mid, bm, c30) { Design = B() }); m.AddMember(new Member(2, mid, b, bm, c30) { Design = B() });
        var v2 = new Member(3, c, mid, sec, c30) { Design = B() }; m.AddMember(v2);
        // pilar que nasce na viga V3 (x 10..16), pilar em x=13 de z=3 a 6, topo travado
        var d0 = m.AddNode(11, 10, 0, 3); var dm = m.AddNode(12, 13, 0, 3); var d1 = m.AddNode(13, 16, 0, 3); var top = m.AddNode(14, 13, 0, 6);
        m.AddSupport(new Support(d0, [true, true, true, true, false, false])); m.AddSupport(new Support(d1, [false, true, true, false, false, false])); m.AddSupport(new Support(top, [true, true, false, false, false, false]));
        m.AddMember(new Member(11, d0, dm, new RectangleSection(0.25, 0.60).ToCoreSection(), c30) { Design = B() }); m.AddMember(new Member(12, dm, d1, new RectangleSection(0.25, 0.60).ToCoreSection(), c30) { Design = B() });
        m.AddMember(new Member(13, dm, top, col, c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        var q = new LoadCase("G");
        q.Add(new MemberUniformLoad(v2, LoadDirection.GlobalZ, -20)); q.Add(new NodalLoad(top, Fz: -300));
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU", [(q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("SERV", [(q, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var doc = ModelBridge.FromModel(m);
        var set = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken);
        var model = ModelBridge.ToModel(doc);
        var checks = new ConcreteMemberDesigner().Check(model, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken);
        // V2 (15 × 40) se apoia no meio de V1 (20 × 50): h1 ≤ h2, As,susp = Rd·(0,40/0,50)/fyd; só a barra 1 de V1 avisa.
        var rd = Math.Abs(new ResultDesignForces(set).ForcesAt(3, "ELU", v2.Length)!.Vz);
        var hanger = Assert.Single(checks.SelectMany(r => r.Notes), n => n.Id == "ARMADURA_SUSPENSAO");
        Assert.Contains("barra 3", hanger.Message);
        Assert.Contains((rd * 0.8 / (500_000 / 1.15) * 1e4).ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " cm²", hanger.Message);
        Assert.Contains(hanger, checks.Single(r => r.MemberId == 1).Notes);

        // Estribos gravados em V1, φ8 c/10 com 2 ramos (10,05 cm²/m): a sobra sobre os da cortante numa faixa de
        // 0,15 + 0,40 = 0,55 m leva a suspensão, e o aviso vira verificação que atende.
        model.Reinforcements = [new MemberReinforcement(1) { Stirrups = new StirrupSet(0.008, 0.10) }];
        var withStirrups = new ConcreteMemberDesigner().Check(model, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken).Single(r => r.MemberId == 1);
        Assert.DoesNotContain(withStirrups.Notes, n => n.Id == "ARMADURA_SUSPENSAO");
        var susp = Assert.Single(withStirrups.Checks, c => c.Id == "ARMADURA_SUSPENSAO");
        var need = withStirrups.Checks.Single(c => c.Id == "CORTANTE").Trail.Symbols.Single(x => x.Name == "Asw/s").Value / 1e4;
        Assert.Equal(rd * 0.8 / (500_000 / 1.15) / ((2 * Math.PI * 0.008 * 0.008 / 4 / 0.10 - need) * 0.55), susp.Utilization, 6);
        Assert.True(susp.Utilization < 1);

        // Pilar sobre a viga de 60 cm (C30, cobrimento de 3 cm): ℓb = φ/4·fyd/fbd = 33,4φ; 57 cm de altura útil
        // ancoram φ16 (53 cm), não φ20 (67 cm).
        var onBeam = Assert.Single(checks.Single(r => r.MemberId == 13).Notes, n => n.Id == "PILAR_SOBRE_VIGA");
        Assert.Contains("viga 11", onBeam.Message);
        Assert.Contains("até φ16", onBeam.Message);
        Assert.DoesNotContain(checks.Where(r => r.MemberId != 13).SelectMany(r => r.Notes), n => n.Id == "PILAR_SOBRE_VIGA");
    }
}
