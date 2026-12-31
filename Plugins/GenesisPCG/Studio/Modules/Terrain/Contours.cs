using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Studio {
    sealed class ContourLayer {
        public BitmapSource Image;
    }

    // Only the dispatcher accesses the cache and request state.
    readonly Dictionary<(int Tier, double Step), ContourLayer> contourCache =
        new Dictionary<(int, double), ContourLayer>();
    Terrain contourTerrain;
    (int Tier, double Step) contourKey;
    CancellationTokenSource contourRequest;
    ContourLayer lastContours;

    void CancelContours() {
        contourRequest?.Cancel();
        contourRequest = null;
    }

    void ClearContours() {
        CancelContours();
        contourCache.Clear();
        lastContours = null;
    }

    void Isolines(DrawingContext dc) {
        if (ground == null || view != "Contours") return;
        if (contourTerrain != ground) {
            ClearContours();
            contourTerrain = ground;
        }

        if (!double.TryParse(El<TextBox>("IsolineM").Text, out var meters) ||
            !(meters > 0) || double.IsInfinity(meters) || double.IsInfinity(meters * 100)) {
            CancelContours();
            return;
        }

        double extent = Math.Max(ground.dx, ground.dy) * zoom;
        int tier = extent < 310 ? 0 : extent < 620 ? 1 : extent < 1250 ? 2 : 3;
        double step = Math.Max(meters * 100, (ground.max - ground.min) / 120) *
                      (tier == 0 ? 4 : tier == 1 ? 2 : 1);
        var key = (tier, step);
        if (!key.Equals(contourKey)) CancelContours();

        if (contourCache.TryGetValue(key, out var layer)) {
            lastContours = layer;
        } else {
            if (contourRequest == null) {
                contourKey = key;
                BuildContoursAsync(ground, key);
            }
            layer = lastContours;
        }

        if (layer == null) return;
        var origin = Screen(new Point(ground.x, ground.y));
        var bounds = new Rect(origin, new Size(ground.dx * zoom, ground.dy * zoom));
        dc.DrawImage(layer.Image, bounds);
    }

    async void BuildContoursAsync(Terrain terrain, (int Tier, double Step) key) {
        var request = new CancellationTokenSource();
        contourRequest = request;
        var token = request.Token;
        try {
            await Task.Delay(65, token);
            // Sculpting can change the live array in place. Give the worker its own samples.
            var heights = (float[])terrain.z.Clone();
            int resolution = key.Tier <= 1 ? 512 : key.Tier == 2 ? 1024 : 2048;
            var result = await Task.Run(() =>
                RasterContours(heights, terrain.w, terrain.h, terrain.dx, terrain.dy,
                               key.Step, resolution, token), token);
            if (contourRequest != request || ground != terrain || view != "Contours") return;

            if (contourCache.Count >= 3) contourCache.Remove(contourCache.Keys.First());
            contourCache[key] = result;
            board.InvalidateVisual();
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
        } catch (Exception ex) {
            if (contourRequest == request) Report("Contours: " + ex.Message);
        } finally {
            if (contourRequest == request) contourRequest = null;
            request.Dispose();
        }
    }

    static ContourLayer RasterContours(float[] z, int w, int h, double dx, double dy,
                                       double step, int resolution, CancellationToken token) {
        double scale = resolution / Math.Max(dx, dy);
        int width = Math.Max(2, (int)Math.Round(dx * scale));
        int height = Math.Max(2, (int)Math.Round(dy * scale));
        var pixels = new byte[width * height * 4];
        var crossings = new Point[4];

        // Pixels are premultiplied and shared edges use maximum coverage to avoid dark seams.
        void Plot(int x, int y, double coverage, bool major) {
            if ((uint)x >= width || (uint)y >= height) return;
            int index = (y * width + x) * 4;
            int alpha = (int)(coverage * (major ? 206 : 158));
            if (alpha <= pixels[index + 3]) return;
            pixels[index] = (byte)((major ? 137 : 132) * alpha / 255);
            pixels[index + 1] = (byte)((major ? 176 : 174) * alpha / 255);
            pixels[index + 2] = (byte)((major ? 190 : 143) * alpha / 255);
            pixels[index + 3] = (byte)alpha;
        }

        void Draw(Point a, Point b, bool major, double level) {
            double ax = a.X * (width - 1) / (w - 1), ay = a.Y * (height - 1) / (h - 1);
            double vx = b.X * (width - 1) / (w - 1) - ax;
            double vy = b.Y * (height - 1) / (h - 1) - ay;
            int samples = Math.Max(1, (int)Math.Ceiling(2 * Math.Max(Math.Abs(vx), Math.Abs(vy))));
            for (int j = 0; j <= samples; j++) {
                double x = ax + vx * j / samples, y = ay + vy * j / samples;
                int ix = (int)x, iy = (int)y;
                double u = x - ix, v = y - iy;
                Plot(ix, iy, (1 - u) * (1 - v), major);
                Plot(ix + 1, iy, u * (1 - v), major);
                Plot(ix, iy + 1, (1 - u) * v, major);
                Plot(ix + 1, iy + 1, u * v, major);
            }
        }

        for (int y = 0; y < h - 1; y++) {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < w - 1; x++) {
                int i = y * w + x;
                double a = z[i], b = z[i + 1], c = z[i + 1 + w], d = z[i + w];
                double lo = Math.Min(Math.Min(a, b), Math.Min(c, d));
                double hi = Math.Max(Math.Max(a, b), Math.Max(c, d));
                if (lo < -1e30 || !(hi > lo)) continue;
                for (double n = Math.Floor(lo / step) + 1; n * step <= hi; n++) {
                    double level = n * step;
                    int count = 0;
                    if ((a < level) != (b < level)) crossings[count++] = new Point(x + (level - a) / (b - a), y);
                    if ((b < level) != (c < level)) crossings[count++] = new Point(x + 1, y + (level - b) / (c - b));
                    if ((c < level) != (d < level)) crossings[count++] = new Point(x + 1 - (level - c) / (d - c), y + 1);
                    if ((d < level) != (a < level)) crossings[count++] = new Point(x, y + 1 - (level - d) / (a - d));
                    bool major = n % 5 == 0;
                    if (count == 2) Draw(crossings[0], crossings[1], major, level);
                    if (count == 4) {
                        // Resolve the ambiguous marching-squares case using the bilinear saddle.
                        double determinant = (a - level) * (c - level) - (b - level) * (d - level);
                        int next = determinant >= 0 ? 1 : 3;
                        Draw(crossings[0], crossings[next], major, level);
                        Draw(crossings[2], crossings[4 - next], major, level);
                    }
                }
            }
        }

        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        image.Freeze();
        return new ContourLayer { Image = image };
    }
}