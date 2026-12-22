using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// 5.4a: clique pela face do perfil e janela/cruzada pegando panos e lajes. Geometria na tela, sem cálculo de engenharia.
public class FramePickTests
{
    private static Vec2[] Square(double x0, double y0, double x1, double y1) => [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];

    private static Frame Make() => new()
    {
        Width = 400,
        Height = 300,
        Options = new DisplayOptions(),
        // Barra 1: eixo em y = 50, face de 40 px de altura (perfil alto visto de lado). Barra 2 na frente, cruzando.
        MemberAxes = [(new Vec2(0, 50), new Vec2(200, 50), 1), (new Vec2(100, 0), new Vec2(100, 100), 2)],
        Body =
        [
            new FacePrim(Square(0, 30, 200, 70), 0.5, FaceKind.Member, 1, 10),
            new FacePrim(Square(90, 0, 110, 100), 0.5, FaceKind.Member, 2, 5),
        ],
        Panels = [(Square(250, 150, 350, 250), 7, 0.0)],
        Plates = [(Square(20, 150, 120, 250), 3, 0.0, 0.12, [])],
        // Apoio no nó 5 em (300, 100), símbolo para baixo na tela; nó desenhado no mesmo ponto.
        Nodes = [new NodePrim(new Vec2(300, 100), 5, true)],
        Supports = [new SupportPrim(new Vec2(300, 100), SupportKind.Fixed, new Vec2(0, 1), 5)],
    };

    [Fact]
    public void Support_symbol_below_the_node_picks_the_support_and_the_node_point_still_picks_the_node()
    {
        var f = Make();
        Assert.Equal(new PickHit(PickKind.Support, 5), f.Pick(new Vec2(301, 111)));
        Assert.Equal(new PickHit(PickKind.Node, 5), f.Pick(new Vec2(300, 101)));
        var box = f.SelectInRect(new Vec2(290, 90), new Vec2(310, 110), crossing: false);
        Assert.Equal([5], box.Supports);
        Assert.Empty(f.SelectInRect(new Vec2(290, 90), new Vec2(310, 110), false, ElementKinds.Nodes).Supports);
    }

    [Fact]
    public void Click_on_the_profile_face_picks_the_member_in_front()
    {
        var f = Make();
        Assert.Equal(new PickHit(PickKind.Member, 1), f.Pick(new Vec2(30, 65)));   // 15 px do eixo, dentro da face
        Assert.Equal(new PickHit(PickKind.Member, 2), f.Pick(new Vec2(108, 35)));  // as duas faces: vale a da frente
        Assert.Null(f.Pick(new Vec2(30, 90)));
        Assert.Equal(new PickHit(PickKind.Panel, 7), f.Pick(new Vec2(300, 200)));
    }

    [Fact]
    public void Window_takes_whole_panels_and_plates_and_crossing_takes_touched_ones()
    {
        var f = Make();
        var window = f.SelectInRect(new Vec2(10, 140), new Vec2(360, 260), crossing: false);
        Assert.Equal([7], window.Panels);
        Assert.Equal([3], window.Plates);

        // Janela que pega só metade do pano: fica de fora; a cruzada pega.
        Assert.Empty(f.SelectInRect(new Vec2(240, 140), new Vec2(300, 260), crossing: false).Panels);
        Assert.Equal([7], f.SelectInRect(new Vec2(300, 260), new Vec2(240, 140), crossing: true).Panels);
        // Cruzada inteira dentro da laje (sem canto nem lado dentro do retângulo).
        Assert.Equal([3], f.SelectInRect(new Vec2(60, 190), new Vec2(80, 210), crossing: true).Plates);
        // Filtro de seleção.
        Assert.Empty(f.SelectInRect(new Vec2(10, 140), new Vec2(360, 260), false, ElementKinds.Nodes | ElementKinds.Members).Panels);
    }
}
