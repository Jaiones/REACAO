using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Emenda e base engastadas do gerador (ADR 0164, item 6): os valores iniciais não aguentam o momento e o degrau
/// escolhido passa na verificação que já existe (emenda: Pfeil, 8. ed., 9.4.2; base: NBR 8800, 6.7).
/// </summary>
public class SpliceBaseSizingTests
{
    private sealed class Forces(double n, double m) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, 0, 30, 0, m, 0), new SectionForces(3, n, 0, 30, 0, m, 0) };
    }

    /// <summary>Trezentas combinações que variam o momento e o sinal da normal; conta as leituras.</summary>
    private sealed class Many : IDesignForces
    {
        public int Reads;

        public IReadOnlyList<DesignCombination> Combinations { get; } = [.. Enumerable.Range(0, 300).Select(i => new DesignCombination($"C{i}", true))];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            Interlocked.Increment(ref Reads);
            var i = int.Parse(combination[1..], System.Globalization.CultureInfo.InvariantCulture);
            return [new(0, i % 2 == 0 ? -200 - i : 20 + i / 10.0, 0, 20 + i % 7, 0, 30 + i % 90, 0), new(4, 0, 0, 0, 0, 0, 0)];
        }
    }

    // No galpão com ponte rolante (12 mil combinações) cada degrau da base relia e verificava todas: 50 s dos 154 s da proposta.
    [Fact]
    public void Base_com_muitas_combinacoes_passa_em_todas_lendo_os_esforcos_poucas_vezes()
    {
        var model = new StructuralModel();
        var foot = model.AddNode(1, 0, 0, 0);
        Add(model, 1, foot, model.AddNode(2, 0, 0, 4), "VS 450 x 51");
        var forces = new Many();
        var start = ConnectionDefaults.ColumnBase(model, 1, 1, 1);
        Assert.Contains(ColumnBaseDesign.Each(model, forces, start).Checks, k => !k.Result.Ok);

        forces.Reads = 0;
        var sized = SpliceBaseSizing.Size(model, forces, start);
        Assert.InRange(forces.Reads, 300, 300 * 12);

        var checks = ColumnBaseDesign.Each(model, forces, sized).Checks;
        Assert.Equal(300, checks.Count);
        Assert.All(checks, k => Assert.True(k.Result.Ok, k.Combination));
    }

    private static Member Add(StructuralModel model, int id, Node a, Node b, string profile) =>
        model.AddMember(new Member(id, a, b, new Section(profile, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, profile) },
            SteelGrades.MR250.ToCoreMaterial()));

    // Emenda como genérica (cortes nas duas barras): não é cartela de cruzamento; ia para o contraventamento e saía
    // "Nenhuma diagonal cruza a barra" sem verificar (varredura de 26/12).
    [Fact]
    public void Emenda_como_generica_nao_e_lida_como_cruzamento()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 3, 0, 3);
        Add(model, 1, model.AddNode(2, 0, 0, 3), n1, "VS 450 x 51");
        Add(model, 2, n1, model.AddNode(3, 6, 0, 3), "VS 450 x 51");
        var generic = Reacao.Connections.Model.ConnectionTemplates.ToGeneric(model, ConnectionDefaults.Splice(model, 1, 1, 1, 2));
        Assert.Empty(Reacao.Connections.Model.BracingTemplates.ReadAll(model, generic));
        Assert.Null(BracingDesign.Governing(model, new Forces(0, 50), generic));
    }

    [Fact]
    public void Emenda_da_VS_450_sobe_ate_aguentar_200_kNm()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 3, 0, 3);
        Add(model, 1, model.AddNode(2, 0, 0, 3), n1, "VS 450 x 51");
        Add(model, 2, n1, model.AddNode(3, 6, 0, 3), "VS 450 x 51");
        var forces = new Forces(0, 200);
        var start = ConnectionDefaults.Splice(model, 1, 1, 1, 2);
        Assert.False(SpliceDesign.Governing(model, forces, start).Trail!.Verdict!.Ok);

        var sized = SpliceBaseSizing.Size(model, forces, start);
        Assert.True(SpliceDesign.Governing(model, forces, sized).Trail!.Verdict!.Ok);
        Assert.True(sized.FlangeBolts.Count * sized.FlangeBolts.Diameter * sized.FlangeBolts.Diameter > start.FlangeBolts.Count * start.FlangeBolts.Diameter * start.FlangeBolts.Diameter);

        // O gerador faz o mesmo quando recebe os esforços.
        var generated = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true), forces, splices: true);
        Assert.Equal(sized, Assert.IsType<SpliceConnection>(Assert.Single(generated.Connections)));
    }

    /// <summary>
    /// Colapso por rasgamento (NBR 8800 6.5.6) na emenda padrão da VS 450 × 51 (b_f = 200, t_f = 9,5 mm): quatro parafusos
    /// de 16 mm por lado (furo de 18 mm, 20 mm com os 2 mm de 5.2.4), linhas a 130 mm, 70 mm entre colunas, 35 mm às bordas e 40 mm
    /// à junta; tala A36 de 9,5 × 200 × 290. Os blocos de fora governam: A_nt = 2·(35 − 10)·9,5 = 475 mm². Tala: A_gv =
    /// 2·105·9,5 = 1995 mm², A_nv = 2·(105 − 1,5·20)·9,5 = 1425 mm² (0,6·400·1425 &gt; 0,6·250·1995), (0,6·250·1995 + 400·475)/1,35 = 362,4 kN. Mesa
    /// (MR250): A_gv = 2·110·9,5 = 2090 mm², (0,6·250·2090 + 400·475)/1,35 = 373,0 kN.
    /// </summary>
    [Fact]
    public void Emenda_verifica_o_rasgamento_da_tala_e_da_mesa()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 3, 0, 3);
        Add(model, 1, model.AddNode(2, 0, 0, 3), n1, "VS 450 x 51");
        Add(model, 2, n1, model.AddNode(3, 6, 0, 3), "VS 450 x 51");
        var trail = SpliceDesign.Governing(model, new Forces(0, 50), ConnectionDefaults.Splice(model, 1, 1, 1, 2)).Trail!;
        Assert.Equal(362.4, trail.All().Single(x => x.Title == "Colapso por rasgamento da tala da mesa").Value, 0.2);
        Assert.Equal(373.0, trail.All().Single(x => x.Title == "Colapso por rasgamento da mesa da barra").Value, 0.2);

        // Tala comprimida (6.5.4): L_e = 2·40 = 80 mm, r = 9,5/√12 = 2,742 mm, L_e/r = 29,2 > 25; λ_0 = 29,2/π·√(250/200000) =
        // 0,328, χ = 0,658^(0,328²) = 0,956; 0,956·250·(200·9,5)/1,10 = 412,8 kN.
        Assert.Equal(412.8, trail.All().Single(x => x.Title == "Compressão na tala da mesa").Value, 0.5);
    }

    [Fact]
    public void Base_do_CS_250_sobe_ate_aguentar_o_momento()
    {
        var model = new StructuralModel();
        Add(model, 1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), "CS 250 x 52");
        // 130 kN·m: com 150 o filete fixo de 6 mm do pilar na placa já não passa (1,02, ColumnBaseDesignTests).
        var forces = new Forces(-300, 130);
        var start = ConnectionDefaults.ColumnBase(model, 1, 1, 1);
        Assert.False(Ok(model, forces, start));

        var sized = SpliceBaseSizing.Size(model, forces, start);
        Assert.True(Ok(model, forces, sized));
        Assert.Equal((0.5 * start.Anchors - 1) * start.A2 + 2 * start.A1, (0.5 * sized.Anchors - 1) * sized.A2 + 2 * sized.A1, 1e-12); // mesma largura
    }

    [Fact]
    public void Pre_dimensionamento_verifica_base_em_cada_apoio_sem_ligacao_sem_gravar_no_modelo()
    {
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(3, 6, 0, 0));
        Add(model, 1, a, model.AddNode(2, 0, 0, 3), "CS 250 x 52");
        Add(model, 2, b, model.AddNode(4, 6, 0, 3), "CS 250 x 52");
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        model.Connections = [ConnectionDefaults.ColumnBase(model, 7, 3, 2)];
        var forces = new Forces(-300, 130);

        var check = Assert.Single(ConnectionChecks.PreliminaryBases(model, forces));

        // Só o apoio 1, que não tinha base; a base sai dimensionada (a inicial não aguenta, teste acima) e o modelo fica igual.
        var made = Assert.IsType<ColumnBaseConnection>(check.Connection);
        Assert.Equal(1, made.Node);
        Assert.Null(check.Problem);
        Assert.True(check.Trail!.Verdict!.Ok);
        Assert.Equal(7, Assert.Single(model.Connections).Id);
    }

    private static bool Ok(StructuralModel model, IDesignForces forces, ColumnBaseConnection c)
    {
        try
        {
            return ColumnBaseDesign.Governing(model, forces, c).Check!.Result.Ok;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
