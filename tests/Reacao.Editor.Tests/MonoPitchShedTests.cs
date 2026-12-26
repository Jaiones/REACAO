using Xunit;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Tests;

/// <summary>Galpão de uma água no gerador: geometria conferida à mão (vão 20 m, beiral baixo 6 m, alto 9 m, 3 módulos de 6 m).</summary>
public class MonoPitchShedTests
{
    private static readonly Vec3 O = new(0, 0, 0);

    [Fact]
    public void Mono_pitch_lines_rise_from_the_low_to_the_high_eave()
    {
        var lines = GeneratorEdits.ShedLines(O, 20, [6, 6, 6], 6, 9, 4, sagRods: 1, girtSpaces: 3, gableEnds: true, gablePosts: 3, monoSlope: true);
        // Pilares: os da esquerda até 6 m, os da direita até 9 m.
        var columns = lines.Where(l => l.Role == MemberRole.Column && !l.Post).ToList();
        Assert.Equal(6, columns.Where(l => l.Start.X == 0).Max(l => l.End.Z), 9);
        Assert.Equal(9, columns.Where(l => l.Start.X == 20).Max(l => l.End.Z), 9);
        // Cobertura num plano: cada viga do pórtico tem a inclinação 3/20 e 2·4 = 8 trechos.
        var rafters = lines.Where(l => l.Role == MemberRole.Beam).ToList();
        Assert.Equal(4 * 8, rafters.Count);
        Assert.All(rafters, l => Assert.Equal(3.0 / 20, (l.End.Z - l.Start.Z) / (l.End.X - l.Start.X), 9));
        // Terças: todas giradas pela mesma inclinação (alma perpendicular à água).
        var purlins = lines.Where(l => l.Role == MemberRole.Purlin && !l.Girt).ToList();
        Assert.Equal(9 * 3 * 2, purlins.Count); // 9 linhas × 3 módulos × 2 partes (uma corrente)
        Assert.All(purlins, l => Assert.Equal(-Math.Atan2(3, 20), l.Roll, 9));
        // Parede alta: longarinas a 2, 4, 6 e 8 m (o mesmo espaçamento da baixa até meio espaço abaixo do beiral alto).
        var highGirts = lines.Where(l => l.Girt && l.Start.X == 20 && l.End.X == 20).Select(l => l.Start.Z).Distinct().Order().ToList();
        Assert.Equal([2.0, 4.0, 6.0, 8.0], highGirts);
        var lowGirts = lines.Where(l => l.Girt && l.Start.X == 0 && l.End.X == 0).Select(l => l.Start.Z).Distinct().Order().ToList();
        Assert.Equal([2.0, 4.0], lowGirts);
        // Pilarete no meio do oitão (ímpar vale: não há cumeeira no meio) chega à viga na reta do beiral baixo ao alto.
        var post = lines.Where(l => l.Post && Math.Abs(l.Start.X - 10) < 1e-9).Max(l => l.End.Z);
        Assert.Equal(7.5, post, 9);
    }

    [Fact]
    public void Mono_pitch_panels_are_one_roof_plane_and_trapezoidal_gables()
    {
        var panels = GeneratorEdits.ShedPanels(O, 20, [6, 6, 6], 6, 9, monoSlope: true);
        Assert.Equal(5, panels.Count);
        Assert.Equal(4, panels[2].Count); // oitão trapezoidal
        Assert.Equal(9, panels[1].Max(p => p.Z), 9); // parede alta
        // Cobertura plana: os quatro cantos no mesmo plano.
        var r = panels[4];
        var n = Vec3.Cross(r[1] - r[0], r[2] - r[1]);
        Assert.Equal(0, Vec3.Dot(r[3] - r[0], n), 9);
    }

    [Fact]
    public void Mono_pitch_shed_has_a_single_nave()
    {
        Assert.Throws<ArgumentException>(() => GeneratorEdits.ShedLines(O, 20, [6], 6, 9, 4, naves: 2, monoSlope: true));
    }
}
