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
        Assert.Equal(expected.Count, r.Trail!.Steps.Count);
        Assert.Equal(expected.Max(x => x.Utilization), r.Trail.Verdict!.Utilization, 1e-9);
    }

    [Fact]
    public void Escolha_do_usuario_define_o_tipo()
    {
        var bolted = ConnectionGenerator.GeneratePreferred(ConnectionGeneratorTests.Model(), new ConnectionPreference());
        Assert.Equal(3, bolted.Connections.Count);
        Assert.All(bolted.Connections, c => Assert.IsType<ShearPlateConnection>(c));

        // Rígida: estendida na mesa do pilar, rente na alma; na viga principal ela não vai e fica a articulada.
        var rigid = ConnectionGenerator.GeneratePreferred(ConnectionGeneratorTests.Model(), new ConnectionPreference(Rigid: true));
        Assert.IsType<GenericConnection>(Assert.Single(rigid.Connections, c => c.Face == SupportFace.ColumnFlange));
        Assert.IsType<EndPlateConnection>(Assert.Single(rigid.Connections, c => c.Face == SupportFace.ColumnWeb));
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
