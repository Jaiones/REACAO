using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Vista OpenGL: a malha 3D da cena e o clique por ela (pedido do João, 19/12).</summary>
public sealed partial class ViewDocumentViewModel
{
    private bool _gpuBodies;

    /// <summary>
    /// A vista OpenGL está de pé e desenha os corpos (barras em perfil, cascas, sólidos, mapas, grade). O quadro deixa
    /// de montar as faces das barras e o clique nas faces passa pela malha 3D. Falso: o Skia desenha tudo, como antes.
    /// </summary>
    public bool GpuBodies
    {
        get => _gpuBodies;
        set
        {
            if (_gpuBodies == value)
                return;
            _gpuBodies = value;
            Invalidate();
        }
    }

    private SceneMesh? _sceneMesh;
    private (SceneModel, bool, ViewRange?, object?) _sceneMeshKey;

    /// <summary>Malha 3D da cena, refeita só quando o modelo ou o que muda a geometria muda (não a câmera).</summary>
    public SceneMesh SceneMesh(DisplayOptions options)
    {
        var key = (_scene, options.ShowProfiles, options.Range, (object?)(options.Results?.Map ?? options.WindMap));
        if (_sceneMesh is null || !key.Equals(_sceneMeshKey))
        {
            _sceneMesh = Reacao.Editor.Scene.SceneMesh.Build(_scene, options);
            _sceneMeshKey = key;
        }

        return _sceneMesh;
    }

    /// <summary>No quadro da vista OpenGL, as faces respondem ao clique pela malha: pega o que está na frente.</summary>
    private void AttachSurfacePick(Frame frame, double width, double height)
    {
        var mesh = SceneMesh(frame.Options);
        var camera = Camera.Clone();
        frame.SurfacePick = p =>
        {
            var (o, d) = camera.Ray(p, width, height);
            return mesh.Pick(o, d) is { } h
                ? new PickHit(h.Kind switch { FaceKind.Member => PickKind.Member, FaceKind.Shell => PickKind.Shell, FaceKind.Slab => PickKind.Plate, FaceKind.Stair => PickKind.Stair, _ => PickKind.Solid }, h.Id)
                : null;
        };
    }
}
