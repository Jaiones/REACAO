using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Ligações clássicas montadas como genérica (ADR 0164): chapa de extremidade estendida.</summary>
public class ClassicTemplatesTests
{
    // VS 450 × 51: d = 450 mm, b_f = 200 mm, t_f = 9,5 mm; CS 300 × 62: d = 300 mm (ABNT NBR 5884:2013).
    private const double H = 0.45, Tf = 0.0095;

    /// <summary>Viga no topo do pilar: o pilar termina no nó 1.</summary>
    internal static StructuralModel Top()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var top = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), top, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, top, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        return model;
    }

    private static (double Min, double Max) Span(PartSolid s, Func<Vector3, double> axis)
    {
        var all = s.Faces.SelectMany(f => f).Select(axis).ToList();
        return (all.Min(), all.Max());
    }

    [Fact]
    public void Chapa_estendida_passa_da_mesa_de_cima_com_uma_linha_de_parafusos_fora()
    {
        // Pilar contínuo (barras 1 e 7) com a viga 2 na mesa.
        var model = ConnectionGeneratorTests.Model();
        var c = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
        var plate = ConnectionGeometry.Plates(model, c).Single(p => p.Part == 2);
        Assert.Equal(3 + H / 2 + ClassicTemplates.RowFromFlange + ClassicTemplates.EndDistance, Span(plate, p => p.Z).Max, 1e-9);
        Assert.Equal(3 - H / 2 - 0.025, Span(plate, p => p.Z).Min, 1e-9);
        Assert.Equal(0.15, Span(plate, p => p.X).Min, 1e-9); // na face da mesa do pilar (d/2)

        // Quatro linhas de duas colunas; a de cima fica fora da viga.
        var rows = c.Operations.OfType<BoltOperation>().ToList();
        Assert.Equal(4, rows.Count);
        Assert.All(rows, r => Assert.Equal(2, r.Layout.Count));
        Assert.Single(rows, r => r.At.Z > H / 2);

        // Pilar contínuo: só o enrijecedor da mesa de baixo fica na barra de apoio (a de cima está acima do nó).
        var stiffener = Assert.Single(c.Operations.OfType<StiffenerOperation>());
        Assert.Equal(H / 2 - Tf / 2, stiffener.Position, 1e-9);
    }

    [Fact]
    public void No_topo_do_pilar_o_pilar_sobe_ate_a_borda_e_ganha_os_dois_enrijecedores()
    {
        var model = Top();
        var c = ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange);
        var extend = Assert.Single(c.Operations.OfType<ExtendOperation>());
        Assert.Equal(H / 2 + ClassicTemplates.RowFromFlange + ClassicTemplates.EndDistance, extend.Distance, 1e-9);
        // Chapa de topo e as duas mesas da viga.
        Assert.Equal(3, c.Operations.OfType<StiffenerOperation>().Count());
        var column = ConnectionGeometry.Members(model, c, 0.6).Single(p => p.Part == -1);
        Assert.Equal(3 + extend.Distance, Span(column, p => p.Z).Max, 1e-9);
    }

    [Fact]
    public void Dimensionamento_pelos_elementos_finitos_engrossa_com_o_momento()
    {
        var model = Top();
        GenericConnection Make(double t, double d) => ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange, t, d);
        var small = ConnectionSizing.SizeByFem(model, Make, new[] { new MemberLoad(2, new Vector3(0, 0, -20), new Vector3(0, -10, 0)) }, 0.06);
        Assert.Equal(0.016, small.Operations.OfType<PlateOperation>().Single().Thickness, 1e-9);
        Assert.Equal(0.020, small.Operations.OfType<BoltOperation>().First().Layout.Diameter, 1e-9);

        var loads = new[] { new MemberLoad(2, new Vector3(0, 0, -100), new Vector3(0, -120, 0)) };
        var big = ConnectionSizing.SizeByFem(model, Make, loads, 0.06);
        var t = big.Operations.OfType<PlateOperation>().Single().Thickness;
        var d = big.Operations.OfType<BoltOperation>().First().Layout.Diameter;
        Assert.True(t > 0.016 || d > 0.020);
        var failing = ConnectionFem.Check(model, big, ConnectionFem.Analyze(model, big, loads, 0.06)).Where(x => x.Part > 0 && !x.Ok).Select(x => $"{x.Part} {x.Title}: {x.Utilization:0.00}").ToList();
        Assert.True(failing.Count == 0, string.Join("; ", failing));
    }
}
