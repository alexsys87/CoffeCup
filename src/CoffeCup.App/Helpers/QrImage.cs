using System.Windows;
using System.Windows.Media;
using QRCoder;

namespace CoffeCup.App.Helpers;

/// <summary>A QR code as a vector image: black modules on white with the quiet zone, sharp at any size.</summary>
public static class QrImage
{
    public static DrawingImage? Create(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var matrix = data.ModuleMatrix;
        var size = matrix.Count;

        var modules = new StreamGeometry();
        using (var context = modules.Open())
        {
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    if (!matrix[y][x])
                    {
                        continue;
                    }

                    // Runs of dark modules in a row become one rectangle: fewer figures, no hairline seams.
                    var run = x;
                    while (run + 1 < size && matrix[y][run + 1])
                    {
                        run++;
                    }

                    context.BeginFigure(new Point(x, y), true, true);
                    context.PolyLineTo([new Point(run + 1, y), new Point(run + 1, y + 1), new Point(x, y + 1)], false, false);
                    x = run;
                }
            }
        }

        modules.Freeze();
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, size, size))));
        drawing.Children.Add(new GeometryDrawing(Brushes.Black, null, modules));
        drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
