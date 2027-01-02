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
/// Escolha da ligação por nó: os tipos que atendem vêm do mais leve ao mais pesado, os recusados com o motivo (a rígida
/// na ponta articulada nem é verificada, ADR 0166), e o escolhido vai aos encontros iguais.
/// </summary>
public class ConnectionChoicesTests
{
    private sealed class Forces(double v, double? second = null) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == 12 && second is { } w ? [new(0, 0, 0, w, 0, 0, 0), new(6, 0, 0, w, 0, 0, 0)]
            : new[] { new SectionForces(0, 0, 0, v, 0, 0, 0), new SectionForces(6, 0, 0, v, 0, 0, 0) };
    }

    private static StructuralModel TwoFrames(bool rigid = false, string beam = "VS 450 x 51")
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        for (var i = 0; i < 2; i++)
        {
            var top = model.AddNode(10 * i + 1, 0, 5 * i, 3);
            model.AddMember(new Member(10 * i + 1, model.AddNode(10 * i + 2, 0, 5 * i, 0), top, P("CS 300 x 62"), steel));
            model.AddMember(new Member(10 * i + 2, top, model.AddNode(10 * i + 3, 6, 5 * i, 3), P(beam), steel) { ConnectionAtStart = rigid ? EndConnection.Rigid : EndConnection.Pinned });
        }

        return model;
    }

    [Fact]
    public void Atendem_do_mais_leve_ao_mais_pesado_e_recusados_dizem_por_que()
    {
        var model = TwoFrames();
        var j = new Junction(1, 1, 2, SupportFace.ColumnFlange);

        var ranked = ConnectionChoices.Rank(model, new Forces(80), j);

        var ok = ranked.TakeWhile(r => r.Ok).ToList();
        Assert.NotEmpty(ok);
        Assert.Equal(ok.Select(r => r.Mass).Order(), ok.Select(r => r.Mass));
        Assert.All(ranked.Skip(ok.Count), r => Assert.False(string.IsNullOrEmpty(r.Reason)));
        Assert.Contains(ranked, r => r.Name == "ExtendedEndPlate" && r.Reason!.Contains("articulada", StringComparison.Ordinal));
        // Assento e tê só têm a malha: ficam fora da escolha rápida enquanto um tipo de conta fechada atende.
        Assert.Contains(ranked, r => r.Name == "SeatedAngle" && r.Reason!.StartsWith("só pelos elementos finitos", StringComparison.Ordinal));
        Assert.Empty(model.Connections);

        // O escolhido vai ao outro pórtico, igual a este.
        var alike = Assert.Single(ConnectionChoices.Alike(model, j));
        Assert.Equal(new Junction(11, 11, 12, SupportFace.ColumnFlange), alike);
        var copy = Assert.Single(ConnectionChoices.CopyTo(model, ok[0].Name, [alike]));
        Assert.Equal((11, 12), (copy.Node, copy.SupportedMember));
    }

    /// <summary>
    /// Perfil trocado depois da ligação pronta: a chapa escolhida para o VS 450 não cabe na alma do VS 200 e a ligação vira
    /// pendência (sem veredito, com o motivo), em vez de passar com a conta do perfil antigo.
    /// </summary>
    [Fact]
    public void Ligacao_que_nao_cabe_no_perfil_novo_vira_pendencia()
    {
        var plate = ConnectionChoices.Rank(TwoFrames(), new Forces(80), new Junction(1, 1, 2, SupportFace.ColumnFlange))
            .First(r => r.Ok && r.Connection is ShearPlateConnection).Connection.WithId(1);
        var swapped = TwoFrames(beam: "VS 200 x 19");
        var r = Assert.Single(ConnectionChecks.Run(swapped.WithConnections([plate]), new Forces(80)));
        Assert.Null(r.Trail);
        Assert.Contains("não cabe na alma da viga VS 200 x 19", r.Problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// Pilarete do oitão sob a viga que passa direto: a proposta liga o pilarete na viga e não aponta as duas pontas dela
    /// como encontro sem tipo (galpão com pilaretes, 02/01/2027: 16 avisos de nós que já tinham ligação), nem a corta para
    /// ligá-la nas mesas do pilarete.
    /// </summary>
    [Fact]
    public void Viga_que_passa_sobre_o_pilarete_nao_vira_pendencia()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        static Section P(string d) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == d).ToCoreSection();
        var mid = model.AddNode(1, 4, 0, 6.6);
        model.AddMember(new Member(10, model.AddNode(2, 2.5, 0, 6.375), mid, P("W 250 x 32,7"), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(96, mid, model.AddNode(3, 5, 0, 6.75), P("W 250 x 32,7"), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(95, model.AddNode(4, 4, 0, 4), mid, P("W 150 x 18,0"), steel) { ConnectionAtEnd = EndConnection.Pinned, Design = new MemberDesign { Role = MemberRole.Column } });

        var p = ConnectionChoices.Propose(model, new Forces(10), cancel: TestContext.Current.CancellationToken);

        Assert.Equal(95, Assert.Single(p.Connections).SupportedMember);
        Assert.DoesNotContain(p.Unresolved, u => u.Node == 1);
    }

    /// <summary>
    /// Padronização: o segundo pórtico, com cortante maior, pede chapa mais pesada. Com limite zero de peso a mais os dois
    /// detalhes ficam; com limite folgado o primeiro leva a chapa do segundo (a mais leve não passa no segundo).
    /// </summary>
    [Fact]
    public void Padronizacao_junta_detalhes_dentro_do_limite_de_peso()
    {
        var model = TwoFrames();
        var forces = new Forces(80, 160);
        SteelConnection Plate(Junction j) => ConnectionChoices.Rank(model, forces, j).First(r => r.Ok && r.Connection is ShearPlateConnection).Connection;
        var proposal = new ConnectionProposal([Plate(new Junction(1, 1, 2, SupportFace.ColumnFlange)).WithId(1), Plate(new Junction(11, 11, 12, SupportFace.ColumnFlange)).WithId(2)], []);
        Assert.Equal(2, proposal.Connections.Select(ConnectionChoices.Detail).Distinct().Count());

        Assert.Equal(proposal.Connections, ConnectionChoices.Standardize(model, forces, proposal, 0, TestContext.Current.CancellationToken).Connections);
        var one = ConnectionChoices.Standardize(model, forces, proposal, 1, TestContext.Current.CancellationToken).Connections;
        Assert.Single(one.Select(ConnectionChoices.Detail).Distinct());
        Assert.Equal([(1, 1), (2, 11)], one.Select(c => (c.Id, c.Node)));
        Assert.Equal(proposal.Connections[1], one[1]);
    }

    /// <summary>
    /// Refazer as pendentes: a chapa do VS 450 gravada no VS 200 (perfil trocado) vira pendência, e Redo devolve outra
    /// ligação no mesmo encontro, com o mesmo id, que cabe e passa; a do outro pórtico, que passa, fica de fora.
    /// </summary>
    [Fact]
    public void Refazer_troca_so_a_pendente_pelo_mesmo_id()
    {
        var plate = ConnectionChoices.Rank(TwoFrames(), new Forces(80), new Junction(1, 1, 2, SupportFace.ColumnFlange))
            .First(r => r.Ok && r.Connection is ShearPlateConnection).Connection;
        var swapped = TwoFrames(beam: "VS 200 x 19");
        var fine = ConnectionChoices.Rank(swapped, new Forces(80), new Junction(11, 11, 12, SupportFace.ColumnFlange)).First(r => r.Ok).Connection;
        var model = swapped.WithConnections([plate.WithId(7), fine.WithId(8)]);

        var redo = ConnectionChoices.Redo(model, new Forces(80), cancel: TestContext.Current.CancellationToken);

        var c = Assert.Single(redo.Connections);
        Assert.Equal((7, 1, 2), (c.Id, c.Node, c.SupportedMember));
        Assert.Empty(redo.Unresolved);
        var checks = ConnectionChecks.Run(model.WithConnections([c, fine.WithId(8)]), new Forces(80));
        Assert.All(checks, r => Assert.True(r.Trail?.Verdict?.Ok, r.Problem));
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value)
        {
            lock (this) report(value);
        }
    }

    private sealed class MomentForces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, 0, 0, 60, 0, 0, -90), new SectionForces(6, 0, 0, 60, 0, 0, 90) };
    }

    /// <summary>
    /// Escolha rápida: a chapa estendida vai só pela conta fechada (método dos componentes, o mesmo passo que a
    /// verificação completa traz junto dos elementos finitos), sem a malha.
    /// </summary>
    [Fact]
    public void Escolha_rapida_usa_a_conta_fechada_da_chapa_estendida()
    {
        var model = TwoFrames(rigid: true);
        var j = new Junction(1, 1, 2, SupportFace.ColumnFlange);
        model.Connections = [.. ConnectionChoices.CopyTo(model, "ExtendedEndPlate", [j])];

        var quick = Assert.Single(ConnectionChecks.Run(model, new MomentForces(), closedFormFirst: true));
        Assert.Equal("ligacao.conta-fechada", quick.Trail!.Id);
        Assert.DoesNotContain(quick.Trail.All(), s => s.Id.StartsWith("ligacao.mef", StringComparison.Ordinal));
        var norm = EndPlateMomentDesign.Governing(model, new MomentForces(), (GenericConnection)model.Connections[0])!;
        Assert.Equal(norm.Verdict!.Utilization, quick.Trail.Steps[0].Verdict!.Utilization, 9);
    }

    /// <summary>
    /// Viga inclinada a 10 % no pilar (galpão): a chapa estendida fica no esquadro da viga e entraria no pilar, então a escolha
    /// só oferece o joelho, e a estendida gravada reprova com o motivo (galpão de 3 naves, 20 encontros sem tipo em 01/01/2027).
    /// </summary>
    [Fact]
    public void Viga_inclinada_nao_recebe_chapa_estendida()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var top = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 0), top, P("CS 300 x 62"), steel));
        model.AddMember(new Member(2, top, model.AddNode(3, 6, 0, 3.6), P("VS 450 x 51"), steel));

        var kinds = ClassicTemplates.Options(model, 1, 1, 1, 2, SupportFace.ColumnFlange).Select(o => o.Kind).ToList();
        Assert.Contains(ClassicKind.HaunchedKnee, kinds);
        Assert.DoesNotContain(ClassicKind.ExtendedEndPlate, kinds);
        Assert.DoesNotContain(ClassicKind.WeldedBeam, kinds);

        model.Connections = [ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange)];
        var check = Assert.Single(ConnectionChecks.Run(model, new MomentForces(), closedFormFirst: true));
        Assert.Contains(check.Trail!.All(), s => s.Id == "interferencia.esquadro");
        Assert.False(check.Trail!.Verdict!.Ok);
    }

    private sealed class AxialForces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("C1", true) };

        // Pilares (1 e 11) comprimidos; vigas com a cortante de 80 kN.
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => memberId % 10 == 1
            ? new[] { new SectionForces(0, -150, 0, 0, 0, 0, 0), new SectionForces(3, -150, 0, 0, 0, 0, 0) }
            : new[] { new SectionForces(0, 0, 0, 80, 0, 0, 0), new SectionForces(6, 0, 0, 80, 0, 0, 0) };
    }

    /// <summary>
    /// Encontros de mesma geometria sobem os degraus pela malha uma vez: o outro começa no degrau já confirmado do primeiro,
    /// nunca abaixo do seu, e só quando é o mesmo modelo pronto (a verificação completa de cada um continua).
    /// </summary>
    [Fact]
    public void Encontro_de_mesma_geometria_parte_do_degrau_ja_confirmado()
    {
        var model = TwoFrames(rigid: true);
        var j = new Junction(1, 1, 2, SupportFace.ColumnFlange);
        var plate = (GenericConnection)ConnectionChoices.CopyTo(model, "ExtendedEndPlate", [j]).Single();
        var knee = (GenericConnection)ConnectionChoices.CopyTo(model, "HaunchedKnee", [j]).Single();
        var rungs = ConnectionChoices.Rungs(model, plate)!;
        Assert.Equal(16, rungs.Count);
        Assert.Equal(5, ConnectionChoices.StartRung(rungs, rungs[2], rungs[5]));
        Assert.Equal(5, ConnectionChoices.StartRung(rungs, rungs[5], rungs[2]));
        Assert.Equal(2, ConnectionChoices.StartRung(rungs, rungs[2], ConnectionChoices.Rungs(model, knee)![9]));
        Assert.Equal(2, ConnectionChoices.StartRung(rungs, rungs[2], null));
    }

    /// <summary>O projeto inteiro: o tipo mais leve em cada encontro e a base pré-dimensionada em cada apoio, sem gravar.</summary>
    [Fact]
    public void Proposta_liga_encontros_e_bases_sem_gravar()
    {
        var model = TwoFrames();
        foreach (var n in model.Nodes.Where(n => n.Z == 0).ToList())
            model.AddSupport(Support.Pinned(n));

        var forces = new AxialForces();
        var steps = new List<double>();
        var p = ConnectionChoices.Propose(model, forces, new SyncProgress(steps.Add), TestContext.Current.CancellationToken);
        Assert.Equal(1, steps[^1]);
        Assert.Equal(steps.Order(), steps);
        Assert.Throws<OperationCanceledException>(() => ConnectionChoices.Propose(model, forces, cancel: new CancellationToken(true)));

        Assert.Empty(model.Connections);
        Assert.True(p.Unresolved.Count == 0, string.Join(" | ", p.Unresolved));
        Assert.Equal(2, p.Connections.Count(c => c is ColumnBaseConnection));
        Assert.Equal(2, p.Connections.Count(c => c is not ColumnBaseConnection));
        Assert.Equal([1, 2, 3, 4], p.Connections.Select(c => c.Id).Order());
        model.Connections = [.. p.Connections];
        Assert.All(ConnectionChecks.Run(model, forces), r => Assert.True(r.Problem is null && r.Trail!.Verdict!.Ok, r.Problem));
    }

    /// <summary>
    /// Viga baixa contínua no pilar (W 150 x 13,0, galpão de 8 m): a chapa e as cantoneiras da alma não cabem nela, mas a ponta
    /// rígida pede chapa de extremidade estendida. Antes o encontro era recusado na busca, sem tentar as rígidas.
    /// </summary>
    [Fact]
    public void Viga_baixa_continua_recebe_ligacao_rigida()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        static Section P(string d) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == d).ToCoreSection();
        var top = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 0), top, P("W 150 x 13,0"), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddMember(new Member(2, top, model.AddNode(3, 4, 0, 3.6), P("W 150 x 13,0"), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var p = ConnectionChoices.Propose(model, new Forces(5), cancel: TestContext.Current.CancellationToken);
        Assert.True(p.Unresolved.Count == 0, string.Join(" | ", p.Unresolved));
        Assert.Contains(p.Connections, c => c is GenericConnection { Node: 1, Face: SupportFace.ColumnFlange });
    }

    /// <summary>
    /// Pilar sem perfil I de catálogo (2 U em caixão, como no galpão de Pinheiro, Estruturas metálicas, 2ª ed., 2005, cap. 11)
    /// num apoio: a proposta não tem base para ele, e diz isso em vez de omitir em silêncio.
    /// </summary>
    [Fact]
    public void Apoio_de_pilar_sem_base_proposta_avisa()
    {
        var model = TwoFrames();
        foreach (var n in model.Nodes.Where(n => n.Z == 0).ToList())
            model.AddSupport(Support.Pinned(n));
        var column = model.Members.First(m => m.Id == 1);
        model.ReplaceMember(new Member(column.Id, column.Start, column.End, new Section("2U 203 x 17,1", 0.0044, 2.8e-5, 1.4e-5, 1e-7), column.Material));
        var p = ConnectionChoices.Propose(model, new AxialForces(), cancel: TestContext.Current.CancellationToken);
        var u = Assert.Single(p.Unresolved, x => x.Member == 1);
        Assert.Contains("perfil I de catálogo", u.Reason, StringComparison.Ordinal);
        Assert.Single(p.Connections, c => c is ColumnBaseConnection);
    }

    /// <summary>
    /// Diagonal de duas cantoneiras em Z entre os pórticos: nenhum modelo pronto a liga, e a proposta diz isso nas duas
    /// pontas (antes a 2L pelos vértices da tesoura de Pinheiro também ficava assim, sem aviso).
    /// </summary>
    [Fact]
    public void Diagonal_de_2L_em_Z_sem_modelo_avisa()
    {
        var model = TwoFrames();
        var catalog = ProfileCatalogs.All.First(c => c.TryFind("L 50,80 x 6,35", out _));
        var pair = new CatalogReference(catalog.Name, "L 50,80 x 6,35") { Arrangement = "DoubleStar", Connection = "BattenPlates", Data = new Dictionary<string, double> { ["Separation"] = 9.52 } };
        model.AddMember(new Member(30, model.GetNode(1), model.GetNode(12), new Section("2L 50,80 x 6,35", 0.00118, 6e-7, 6e-7, 1e-8) { Profile = pair },
            SteelGrades.MR250.ToCoreMaterial(), MemberBehavior.Truss));
        var p = ConnectionChoices.Propose(model, new AxialForces(), cancel: TestContext.Current.CancellationToken);
        var warned = p.Unresolved.Where(x => x.Member == 30).ToList();
        Assert.Equal(new[] { 1, 12 }, warned.Select(x => x.Node).Order());
        Assert.All(warned, u => Assert.Contains("pelos vértices", u.Reason, StringComparison.Ordinal));
        Assert.DoesNotContain(p.Unresolved, x => x.Member is 1 or 11);
    }

    /// <summary>
    /// Viga contínua chegando na alma do pilar: não há modelo pronto rígido nessa face, e o motivo diz isso (antes repetia
    /// a recusa da primeira articulada; galeria do pórtico espacial, 26/12).
    /// </summary>
    [Fact]
    public void Viga_continua_na_alma_do_pilar_diz_que_falta_modelo_rigido()
    {
        var model = TwoFrames(rigid: true);
        var j = new Junction(1, 1, 2, SupportFace.ColumnWeb);
        var plate = ConnectionChoices.CopyTo(model, "ExtendedEndPlate", [new Junction(1, 1, 2, SupportFace.ColumnFlange)]).Single();
        const string continuous = "a ponta da viga é contínua no cálculo; esta ligação é articulada";
        RankedConnection[] onlyPinned = [new("ShearPlate", plate, false, null, continuous, 1), new("DoubleAngle", plate, false, null, continuous, 1)];
        Assert.Contains("não há modelo pronto rígido na alma do pilar", ConnectionChoices.Why(onlyPinned, j));
        RankedConnection[] other = [new("ShearPlate", plate, false, null, "não cabe", 1), .. onlyPinned];
        Assert.Equal("não cabe", ConnectionChoices.Why(other, j));
        // A articulada que não cabe entre as mesas não muda o motivo: nenhuma articulada serviria.
        RankedConnection[] wide = [new("DoubleAngle", plate, false, null, "não cabe entre as mesas do pilar", 1), .. onlyPinned];
        Assert.Contains("não há modelo pronto rígido na alma do pilar", ConnectionChoices.Why(wide, j));
    }
}
