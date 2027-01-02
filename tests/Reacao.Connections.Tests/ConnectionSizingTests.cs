using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Geração pela escolha do usuário (parafuso ou solda, articulada ou rígida) e dimensionamento automático (ADR 0164).</summary>
public class ConnectionSizingTests
{
    /// <summary>Cortante <paramref name="v"/> (kN) nas duas pontas de todas as barras, numa combinação última.</summary>
    private sealed class Forces(double v) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, 0, 0, v, 0, 0, 0), new SectionForces(6, 0, 0, -v, 0, 0, 0) };
    }

    /// <summary>Momento <paramref name="start"/> e <paramref name="end"/> (kN·m) nas pontas de todas as barras, com cortante de 50 kN.</summary>
    private sealed class Moments(double start, double end) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, 0, 0, 50, 0, start, 0), new SectionForces(6, 0, 0, -50, 0, end, 0) };
    }

    /// <summary>
    /// W 200 × 15,0 na alma do pilar W 150 × 22,5 (d = 152, t_f = 6,6, t_w = 5,8 mm): entre as mesas há 138,8 mm, e as duas abas
    /// de 76 mm com a alma de 4,3 mm no meio pedem 156,3; a chapa de extremidade de 180 mm também não cabe. Fica a chapa de
    /// cisalhamento, com 6,3 mm: a de 9,5 mm puncionaria a alma do pilar (SCI P358, Check 10:
    /// 5,8·400/(250·1,35) = 6,9 mm no MR250).
    /// </summary>
    [Fact]
    public void Viga_na_alma_de_pilar_estreito_sai_com_chapa_fina()
    {
        var model = new StructuralModel();
        var top = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 0), top, ShedAccessoriesTests.S("W 150 x 22,5"), ShedAccessoriesTests.Steel));
        model.AddMember(new Member(2, top, model.AddNode(3, 0, 5, 3), ShedAccessoriesTests.S("W 200 x 15,0"), ShedAccessoriesTests.Steel)
        {
            ConnectionAtStart = new EndConnection(My: 0, Mz: 0), ConnectionAtEnd = new EndConnection(My: 0, Mz: 0),
        });
        var angles = ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 2, SupportFace.ColumnWeb);
        var (needed, free) = ConnectionChecks.TooWide(model, angles)!.Value;
        Assert.Equal(0.1563, needed, 4);
        Assert.Equal(0.1388, free, 4);
        Assert.Contains("não cabe entre as mesas", ConnectionChecks.Check(model, angles, 20).Problem, StringComparison.Ordinal);
        Assert.Null(ConnectionChecks.TooWide(model, ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 2))); // na mesa não há o limite

        var ranked = ConnectionChoices.Rank(model, new Forces(20), new Junction(1, 1, 2, SupportFace.ColumnWeb));
        var plate = Assert.IsType<ShearPlateConnection>(ranked[0].Connection);
        Assert.True(ranked[0].Ok);
        Assert.Equal(0.0063, plate.Plate.Thickness, 9);
        Assert.All(ranked.Where(r => r.Name is "DoubleAngle" or "EndPlate"), r => Assert.Equal("não cabe entre as mesas do pilar", r.Reason));
    }

    [Fact]
    public void Rigidas_do_mesmo_grupo_saem_iguais_pela_de_maior_esforco()
    {
        // Pórtico de dois pilares com a viga nos topos: as duas pontas são o mesmo grupo (perfis e face), com momentos bem
        // diferentes; o dimensionamento roda na de maior momento e as duas saem iguais, aguentando a maior.
        var model = ClassicTemplatesTests.Top();
        model.AddMember(new Member(3, model.AddNode(4, 6, 0, 0), model.GetNode(2), model.GetMember(1).Section, model.GetMember(1).Material));
        var forces = new Moments(-120, 10);
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true), forces, femMesh: 0.06);
        var rigid = made.Connections.OfType<GenericConnection>().Where(c => c.SupportedMember == 2).ToList();
        Assert.Equal(2, rigid.Count);
        Assert.Equal(ConnectionSizing.Key(rigid[0]), ConnectionSizing.Key(rigid[1]));
        Assert.Contains(made.Groups, g => g.Count == 2 && rigid.All(c => g.Contains(c.Id)));
        var heavy = rigid.Single(c => c.Node == 1);
        var loads = ConnectionSizing.GoverningLoads(model, forces, heavy)!;
        Assert.All(ConnectionFem.Check(model, heavy, ConnectionFem.Analyze(model, heavy, loads, 0.06)).Where(x => x.Part > 0), x => Assert.True(x.Ok, x.Title));
        // A escada também passa pela norma (método dos componentes e montagem) antes dos elementos finitos.
        Assert.InRange(ConnectionSizing.NormUtilization(model, forces, heavy), 0, 1);
    }

    [Fact]
    public void Cumeeiras_com_misula_sobem_a_escada_pela_de_maior_momento()
    {
        // Duas cumeeiras de W 410 × 46,1 (mesmo grupo): sem esforços sai o modelo pronto (chapa de 20 mm, M20); com
        // 150 kN·m tracionando a mesa de baixo, a chapa e os parafusos sobem até a norma e os elementos finitos passarem,
        // e as duas saem iguais.
        var model = new StructuralModel();
        var rafter = ShedAccessoriesTests.S("W 410 x 46,1");
        Member Beam(int id, Node a, Node b) => new(id, a, b, rafter, ShedAccessoriesTests.Steel) { Design = new MemberDesign { Role = MemberRole.Beam } };
        for (var k = 0; k < 2; k++)
        {
            var ridge = model.AddNode(10 * k + 2, 10, 8 * k, 7.5);
            model.AddMember(Beam(10 * k + 1, model.AddNode(10 * k + 1, 5, 8 * k, 6.75), ridge));
            model.AddMember(Beam(10 * k + 2, ridge, model.AddNode(10 * k + 3, 15, 8 * k, 6.75)));
        }

        var plain = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true)).Connections.OfType<GenericConnection>()
            .Where(c => c.Template == nameof(ClassicTemplates.ApexHaunch)).ToList();
        Assert.Equal(2, plain.Count);
        var forces = new Moments(150, 150);
        var sized = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true), forces, femMesh: 0.06).Connections.OfType<GenericConnection>()
            .Where(c => c.Template == nameof(ClassicTemplates.ApexHaunch)).ToList();
        Assert.Equal(2, sized.Count);
        Assert.Equal(ConnectionSizing.Key(sized[0]), ConnectionSizing.Key(sized[1]));
        Assert.NotEqual(ConnectionSizing.Key(plain[0]), ConnectionSizing.Key(sized[0]));
        Assert.All(sized, c => Assert.InRange(ConnectionSizing.NormUtilization(model, forces, c), 0, 1));
    }

    [Fact]
    public void Verificacao_do_modelo_confere_as_genericas_pelos_elementos_finitos()
    {
        // Chapa estendida (genérica) no topo do pilar: antes saía "verificação de GenericConnection ainda não feita".
        var model = ClassicTemplatesTests.Top();
        var forces = new Moments(-60, 10);
        model.Connections = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(Rigid: true)).Connections;
        var g = Assert.IsType<GenericConnection>(Assert.Single(model.Connections));
        var r = Assert.Single(ConnectionChecks.Run(model, forces));
        Assert.Null(r.Problem);
        var expected = ConnectionFem.Check(model, g, ConnectionFem.Analyze(model, g, ConnectionSizing.GoverningLoads(model, forces, g)!, 0.05));
        // Mais o passo da norma (método dos componentes, 60 kN·m sobre o M_j,Rd), e o maior dos dois governa.
        Assert.Equal(expected.Count + 1, r.Trail!.Steps.Count);
        var norm = Assert.Single(r.Trail.Steps, s => s.Id == "ligacao.momento");
        Assert.Equal(Math.Max(expected.Max(x => x.Utilization), norm.Verdict!.Utilization), r.Trail.Verdict!.Utilization, 1e-9);
    }

    [Fact]
    public void Chapa_estendida_tambem_se_verifica_pelo_metodo_dos_componentes()
    {
        // Leitura da chapa estendida do modelo pronto (VS 450 × 51 no topo do CS 300 × 62): altura da viga, 90 mm de
        // chapa acima da mesa tracionada, linhas a 45 mm acima da mesa e a 45 e 135 mm abaixo dela (da face de baixo da
        // mesa de 9,5 mm). A linha junto à mesa comprimida fica de fora (metade de baixo).
        var model = ClassicTemplatesTests.Top();
        var g = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
        var j = EndPlateMomentDesign.From(model, g, topTension: true);
        Assert.Equal(0.450, j.Depth, 1e-6);
        Assert.Equal(0.090, j.Extension, 1e-6);
        Assert.Equal(0.025, j.Below, 1e-6);
        Assert.Equal(new[] { -0.045, 0.0545, 0.1445, 0.3955 }, j.Rows.Order().Select(x => Math.Round(x, 4)));
        Assert.NotNull(j.Column);
        Assert.True(j.Column!.TensionStiffener);

        // Na verificação do modelo, o passo da norma entra com o momento da combinação; com momento grande ele reprova.
        model.Connections = new SteelConnection[] { g };
        var r = EndPlateMomentDesign.Resistance(j);
        var ok = EndPlateMomentDesign.Governing(model, new Moments(-0.9 * r.Moment, 0), g)!;
        Assert.True(ok.Verdict!.Ok);
        Assert.Equal(0.9, ok.Verdict.Utilization, 1e-6);
        Assert.False(EndPlateMomentDesign.Governing(model, new Moments(-1.1 * r.Moment, 0), g)!.Verdict!.Ok);

        // A mola da ligação para o Motor (8.3) sai da mesma conta (mesa de cima tracionada).
        Assert.Equal(r.Stiffness, ConnectionStiffness.Initial(model, g).Initial!.Value, 1e-6);

        // Momento positivo traciona a mesa de baixo, que só tem uma linha: resistência menor.
        var bottom = EndPlateMomentDesign.Resistance(EndPlateMomentDesign.From(model, g, topTension: false));
        Assert.True(bottom.Moment < 0.6 * r.Moment);
    }

    [Fact]
    public void Articulada_de_registro_com_momento_na_ponta_reprova()
    {
        // Achado da ponte OpenSees (22/12): a chapa de cisalhamento só lê a cortante e saía "atende" com a ponta
        // contínua. Com 60 kN·m na ponta ela reprova; com a ponta sem momento, o passo não aparece.
        var model = ConnectionGeneratorTests.Model();
        model.Connections = new SteelConnection[] { ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2) };
        var free = Assert.Single(ConnectionChecks.Run(model, new Forces(20)));
        Assert.True(free.Trail!.Verdict!.Ok);
        Assert.DoesNotContain(free.Trail.All(), x => x.Id == "ligacao.momento-na-articulada");

        var hogging = Assert.Single(ConnectionChecks.Run(model, new Moments(-60, -60)));
        Assert.False(hogging.Trail!.Verdict!.Ok);
        var step = Assert.Single(hogging.Trail.All(), x => x.Id == "ligacao.momento-na-articulada");
        Assert.Equal(60, step.Value, 1e-9);
    }

    [Fact]
    public void Escolha_do_usuario_define_o_tipo()
    {
        var bolted = ConnectionGenerator.GeneratePreferred(ConnectionGeneratorTests.Model(), new ConnectionPreference());
        Assert.Equal(3, bolted.Connections.Count);
        Assert.All(bolted.Connections, c => Assert.IsType<ShearPlateConnection>(c));

        // Rígida: estendida na mesa do pilar; na alma, as chapas de continuidade; na viga principal ela não vai e fica a
        // articulada.
        var rigid = ConnectionGenerator.GeneratePreferred(ConnectionGeneratorTests.Model(), new ConnectionPreference(Rigid: true));
        Assert.IsType<GenericConnection>(Assert.Single(rigid.Connections, c => c.Face == SupportFace.ColumnFlange));
        Assert.Equal(nameof(ClassicTemplates.WebContinuity), Assert.IsType<GenericConnection>(Assert.Single(rigid.Connections, c => c.Face == SupportFace.ColumnWeb)).Template);
        Assert.IsType<ShearPlateConnection>(Assert.Single(rigid.Connections, c => c.Face == SupportFace.GirderWeb));

        // Articulada soldada: a chapa soldada no apoio e na alma da viga, sem parafuso.
        var welded = ConnectionGenerator.GeneratePreferred(ConnectionGeneratorTests.Model(), new ConnectionPreference(Welded: true));
        Assert.All(welded.Connections, c =>
        {
            var g = Assert.IsType<GenericConnection>(c);
            Assert.DoesNotContain(g.Operations, o => o is BoltOperation);
            Assert.Contains(g.Operations, o => o is WeldOperation { TargetIsMember: true } w && w.Target == c.SupportedMember);
            Assert.Contains(g.Operations, o => o is WeldOperation { TargetIsMember: true } w && w.Target == c.SupportingMember);
        });
    }

    [Fact]
    public void Cortante_pequena_fica_nos_valores_iniciais_e_grande_sobe_a_escada_ate_passar()
    {
        var model = ConnectionGeneratorTests.Model();
        var start = ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2);

        var small = Assert.IsType<ShearPlateConnection>(ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), new Forces(20)).Connections[0]);
        Assert.Equal(start.Plate.Thickness, small.Plate.Thickness);
        Assert.Equal(start.Bolts.Diameter, small.Bolts.Diameter);

        // A cortante que os valores iniciais não aguentam: a escolhida é mais pesada e passa; o degrau anterior não.
        var v = 1.2 * Capacity(model, start);
        var sized = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), new Forces(v)).Connections[0];
        Assert.True(ConnectionChecks.Check(model, sized, v).Trail!.Verdict!.Ok);
        var ladder = ConnectionSizing.Ladder(start).ToList();
        var at = ladder.FindIndex(c => ConnectionSizing.Key(c) == ConnectionSizing.Key(sized));
        Assert.True(at > 0);
        Assert.All(ladder.Take(at), c => Assert.False(ConnectionChecks.Check(model, c, v).Trail!.Verdict!.Ok));

        // Nenhum degrau passa: fica o de menor aproveitamento, a última das duas ligações articuladas parafusadas.
        var huge = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), new Forces(5000)).Connections[0];
        Assert.False(ConnectionChecks.Check(model, huge, 5000).Trail!.Verdict!.Ok);
    }

    [Fact]
    public void Escada_comeca_nos_valores_iniciais_e_so_engrossa()
    {
        var model = ConnectionGeneratorTests.Model();
        var start = ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 2);
        var ladder = ConnectionSizing.Ladder(start).Cast<DoubleAngleConnection>().ToList();
        Assert.Equal(start.Angles.Thickness, ladder[0].Angles.Thickness);
        Assert.Equal(start.BeamBolts.Diameter, ladder[0].BeamBolts.Diameter);
        Assert.All(ladder, a => Assert.True(a.Angles.Thickness >= start.Angles.Thickness));
        Assert.Equal(0.027, ladder[^1].BeamBolts.Diameter);
    }

    /// <summary>Cortante (kN) em que a ligação chega ao aproveitamento 1 (aproveitamento linear na cortante).</summary>
    private static double Capacity(StructuralModel model, SteelConnection c) =>
        100 / ConnectionChecks.Check(model, c, 100).Trail!.Verdict!.Utilization;
}
