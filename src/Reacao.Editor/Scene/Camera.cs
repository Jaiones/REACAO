namespace Reacao.Editor.Scene;

/// <summary>Projeção da câmera.</summary>
public enum Projection
{
    Orthographic,
    Perspective,
}

/// <summary>
/// Orientação da câmera: <see cref="Yaw"/> é o azimute da direção do olho (a partir de +X, girando para +Y) e
/// <see cref="Pitch"/> a elevação do olho acima do plano horizontal, ambos em radianos.
/// </summary>
public readonly record struct ViewOrientation(double Yaw, double Pitch, string NameKey)
{
    private const double D = Math.PI / 180;

    /// <summary>Planta: olhando de cima, X para a direita e Y para cima na tela.</summary>
    public static ViewOrientation Top => new(-90 * D, 90 * D, "orient.top");
    public static ViewOrientation Bottom => new(90 * D, -90 * D, "orient.bottom");

    /// <summary>Frente: olho do lado de −Y, X para a direita e Z para cima.</summary>
    public static ViewOrientation Front => new(-90 * D, 0, "orient.front");
    public static ViewOrientation Back => new(90 * D, 0, "orient.back");

    /// <summary>Direita: olho do lado de +X, Y para a direita e Z para cima.</summary>
    public static ViewOrientation Right => new(0, 0, "orient.right");
    public static ViewOrientation Left => new(180 * D, 0, "orient.left");

    /// <summary>Isométrica pelo canto de frente, à direita e de cima (padrão da vista 3D).</summary>
    public static ViewOrientation Isometric => Corner(1, -1, 1);

    /// <summary>Isométrica pelo canto (sx, sy, sz), com sinais ±1.</summary>
    public static ViewOrientation Corner(int sx, int sy, int sz) =>
        new(Math.Atan2(sy, sx), sz * Math.Atan(1 / Math.Sqrt(2)), $"orient.iso.{Sign(sx)}{Sign(sy)}{Sign(sz)}");

    private static char Sign(int s) => s > 0 ? '+' : '-';
}

/// <summary>
/// Câmera das vistas (estado só de tela, fora do modelo). Orbita em torno de <see cref="Target"/> com Z sempre para cima.
/// A altura visível no plano do alvo (<see cref="ViewHeight"/>) define a escala nas duas projeções, de modo que
/// trocar de ortográfica para perspectiva mantém o enquadramento.
/// </summary>
public sealed class Camera
{
    private const double MaxPitch = Math.PI / 2;

    public Vec3 Target { get; set; }

    public double Yaw { get; set; }

    public double Pitch { get; set; }

    /// <summary>Altura do mundo visível no plano do alvo, em metros.</summary>
    public double ViewHeight { get; set; } = 20;

    public Projection Projection { get; set; } = Projection.Orthographic;

    /// <summary>Abertura vertical da perspectiva, em radianos.</summary>
    public double FieldOfView { get; set; } = 40 * Math.PI / 180;

    /// <summary>Distância do olho ao alvo na perspectiva (decorre da altura visível e da abertura).</summary>
    public double Distance => ViewHeight / (2 * Math.Tan(FieldOfView / 2));

    /// <summary>Do alvo para o olho (unitário).</summary>
    public Vec3 EyeDirection => new(Math.Cos(Pitch) * Math.Cos(Yaw), Math.Cos(Pitch) * Math.Sin(Yaw), Math.Sin(Pitch));

    /// <summary>Para onde a câmera olha (unitário).</summary>
    public Vec3 Forward => -EyeDirection;

    /// <summary>Direita da tela, sempre horizontal.</summary>
    public Vec3 Right => new(-Math.Sin(Yaw), Math.Cos(Yaw), 0);

    /// <summary>Cima da tela.</summary>
    public Vec3 Up => Vec3.Cross(EyeDirection, Right);

    public Vec3 Eye => Target + EyeDirection * Distance;

    public void SetOrientation(ViewOrientation o)
    {
        Yaw = o.Yaw;
        Pitch = o.Pitch;
    }

    /// <summary>Cópia independente (para comparar estados nos testes e animar).</summary>
    public Camera Clone() => new()
    {
        Target = Target,
        Yaw = Yaw,
        Pitch = Pitch,
        ViewHeight = ViewHeight,
        Projection = Projection,
        FieldOfView = FieldOfView,
    };

    /// <summary>Pixels por metro no plano do alvo.</summary>
    public double Scale(double viewportHeight) => viewportHeight / ViewHeight;

    /// <summary>
    /// Projeta um ponto do mundo na tela. <c>Depth</c> cresce para longe do olho; <c>Visible</c> é falso atrás do olho
    /// (só na perspectiva).
    /// </summary>
    public (Vec2 Screen, double Depth, bool Visible) Project(Vec3 p, double width, double height)
    {
        var s = Scale(height);
        var c = new Vec2(width / 2, height / 2);
        var r = Right;
        var u = Up;
        if (Projection == Projection.Orthographic)
        {
            var d = p - Target;
            return (new Vec2(c.X + Vec3.Dot(d, r) * s, c.Y - Vec3.Dot(d, u) * s), Distance + Vec3.Dot(d, Forward), true);
        }

        var v = p - Eye;
        var z = Vec3.Dot(v, Forward);
        if (z < Distance * 1e-3)
            return (c, z, false);
        var k = Distance / z * s;
        return (new Vec2(c.X + Vec3.Dot(v, r) * k, c.Y - Vec3.Dot(v, u) * k), z, true);
    }

    /// <summary>
    /// Matriz 4×4 da vista OpenGL, em colunas (como o <c>glUniformMatrix4fv</c> lê), que leva o ponto
    /// <c>p − origin</c> às coordenadas de recorte. Em x e y bate com <see cref="Project"/>; a profundidade cobre
    /// <paramref name="depthBounds"/> (o que sai dela é recortado).
    /// </summary>
    public float[] ViewProjection(double width, double height, Vec3 origin, Bounds3 depthBounds)
    {
        var s = Scale(height);
        var (r, u, f) = (Right, Up, Forward);
        var center = depthBounds.IsEmpty ? Target : depthBounds.Center;
        var radius = depthBounds.IsEmpty ? ViewHeight : Math.Max(depthBounds.Size.Length / 2, 1e-3) * 1.05;
        double[] m;
        if (Projection == Projection.Orthographic)
        {
            var e = origin - Target;
            double kx = 2 * s / width, ky = 2 * s / height;
            var zc = Vec3.Dot(center - Target, f);
            m =
            [
                r.X * kx, r.Y * kx, r.Z * kx, Vec3.Dot(e, r) * kx,
                u.X * ky, u.Y * ky, u.Z * ky, Vec3.Dot(e, u) * ky,
                f.X / radius, f.Y / radius, f.Z / radius, (Vec3.Dot(e, f) - zc) / radius,
                0, 0, 0, 1,
            ];
        }
        else
        {
            var e = origin - Eye;
            var dc = Vec3.Dot(center - Eye, f);
            var near = Math.Max(Distance * 1e-3, dc - radius);
            var far = Math.Max(dc + radius, near * 2);
            double kx = 2 * Distance * s / width, ky = 2 * Distance * s / height;
            double a = (far + near) / (far - near), b = -2 * far * near / (far - near);
            m =
            [
                r.X * kx, r.Y * kx, r.Z * kx, Vec3.Dot(e, r) * kx,
                u.X * ky, u.Y * ky, u.Z * ky, Vec3.Dot(e, u) * ky,
                f.X * a, f.Y * a, f.Z * a, Vec3.Dot(e, f) * a + b,
                f.X, f.Y, f.Z, Vec3.Dot(e, f),
            ];
        }

        // Linhas acima; o OpenGL quer colunas.
        var cols = new float[16];
        for (var row = 0; row < 4; row++)
            for (var col = 0; col < 4; col++)
                cols[col * 4 + row] = (float)m[row * 4 + col];
        return cols;
    }

    /// <summary>Raio que passa pelo ponto da tela (origem no plano do olho e direção unitária).</summary>
    public (Vec3 Origin, Vec3 Direction) Ray(Vec2 screen, double width, double height)
    {
        var s = Scale(height);
        var x = (screen.X - width / 2) / s;
        var y = (height / 2 - screen.Y) / s;
        var onTargetPlane = Target + Right * x + Up * y;
        if (Projection == Projection.Orthographic)
            return (onTargetPlane - Forward * Distance, Forward);
        return (Eye, (onTargetPlane - Eye).Normalized());
    }

    /// <summary>Ponto do plano (ponto e normal) sob o cursor; nulo se o raio for paralelo ao plano.</summary>
    public Vec3? Unproject(Vec2 screen, double width, double height, Vec3 planePoint, Vec3 planeNormal)
    {
        var (o, d) = Ray(screen, width, height);
        var den = Vec3.Dot(d, planeNormal);
        if (Math.Abs(den) < 1e-9)
            return null;
        var t = Vec3.Dot(planePoint - o, planeNormal) / den;
        return o + d * t;
    }

    /// <summary>Gira em torno do alvo pelo arrasto em pixels (0,5° por pixel).</summary>
    public void Orbit(double dxPixels, double dyPixels)
    {
        const double k = 0.5 * Math.PI / 180;
        Yaw -= dxPixels * k;
        Pitch = Math.Clamp(Pitch + dyPixels * k, -MaxPitch, MaxPitch);
    }

    /// <summary>Arrasta a vista: o ponto sob o cursor acompanha o mouse.</summary>
    public void Pan(double dxPixels, double dyPixels, double viewportHeight)
    {
        var s = Scale(viewportHeight);
        Target = Target - Right * (dxPixels / s) + Up * (dyPixels / s);
    }

    /// <summary>
    /// Aproxima (<paramref name="factor"/> &lt; 1) ou afasta (&gt; 1) mantendo parado o ponto do plano do alvo sob o cursor.
    /// </summary>
    public void Zoom(double factor, Vec2 anchor, double width, double height)
    {
        if (!(factor > 0))
            return;
        var s = Scale(height);
        var w = Target + Right * ((anchor.X - width / 2) / s) + Up * ((height / 2 - anchor.Y) / s);
        ViewHeight = Math.Clamp(ViewHeight * factor, 1e-3, 1e6);
        Target = w + (Target - w) * factor;
    }

    /// <summary>Enquadra a caixa na tela, com folga relativa <paramref name="margin"/> de cada lado.</summary>
    public void Fit(Bounds3 bounds, double width, double height, double margin = 0.08)
    {
        if (bounds.IsEmpty || width <= 0 || height <= 0)
            return;
        Target = bounds.Center;
        double w = 0, h = 0;
        foreach (var c in bounds.Corners())
        {
            var d = c - Target;
            w = Math.Max(w, Math.Abs(Vec3.Dot(d, Right)));
            h = Math.Max(h, Math.Abs(Vec3.Dot(d, Up)));
        }

        var needed = Math.Max(2 * h, 2 * w * height / width);
        if (Projection == Projection.Perspective)
            needed = Math.Max(needed, bounds.Size.Length * 1.05);
        ViewHeight = Math.Max(needed, 1.0) * (1 + 2 * margin);
    }
}
