using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

partial class Studio {
    async Task TestContours() {
        timer.Stop();
        window.ShowInTaskbar = false;
        window.Left = -5000;
        var heartbeat = new DispatcherTimer(DispatcherPriority.Input) {
            Interval = TimeSpan.FromMilliseconds(10)
        };
        int ticks = 0;
        long maxGap = 0;
        var clock = Stopwatch.StartNew();
        long tickAt = clock.ElapsedMilliseconds;
        heartbeat.Tick += (s, e) => {
            long now = clock.ElapsedMilliseconds;
            maxGap = Math.Max(maxGap, now - tickAt);
            tickAt = now;
            ticks++;
        };
        try {
            string fixture = Environment.GetCommandLineArgs().Last();
            Fire("CityMode");
            await Task.Delay(350);
            ground = new Terrain(fixture);
            var originalSamples = (float[])ground.z.Clone();
            ground.Raster("Height");
            var interval = El<TextBox>("IsolineM");
            interval.Text = "2";
            ViewAs("Height");
            FitMap();
            // Always exercise the full 2 m detail tier, even on smaller displays.
            zoom = 900 / Math.Max(ground.dx, ground.dy);
            var origin = new Point(ground.x, ground.y);
            offset = new Point(40 - origin.X * zoom, 35 - origin.Y * zoom);
            await Task.Delay(100);
            clock.Restart();
            tickAt = 0;
            heartbeat.Start();
            ViewAs("Contours");
            while (contourCache.Count == 0 && clock.ElapsedMilliseconds < 5000) await Task.Delay(10);
            long cold = clock.ElapsedMilliseconds;
            var baseKey = contourKey;
            if (!contourCache.TryGetValue(baseKey, out var first) || ticks < 3)
                throw new Exception("Contour build blocked the dispatcher or produced no layer.");
            heartbeat.Stop();
            long dispatcherGap = maxGap;
            if (dispatcherGap > 300) throw new Exception("Dispatcher paused for " + dispatcherGap + " ms.");
            var image = first.Image;
            var bytes = new byte[image.PixelWidth * image.PixelHeight * 4];
            image.CopyPixels(bytes, image.PixelWidth * 4, 0);
            int[] bands = new int[4];
            for (int i = 3; i < bytes.Length; i += 4)
                if (bytes[i] > 0) bands[4 * (i / (image.PixelWidth * 4)) / image.PixelHeight]++;
            if (bands.Any(b => b == 0)) throw new Exception("Contour overlay has an empty quarter.");

            var pan = Stopwatch.StartNew();
            for (int i = 0; i < 12; i++) {
                offset.X += 7;
                board.InvalidateVisual();
                await board.Dispatcher.InvokeAsync(() => {}, DispatcherPriority.ApplicationIdle);
            }
            pan.Stop();
            if (contourRequest != null || !ReferenceEquals(first, contourCache[baseKey]))
                throw new Exception("Pan invalidated the cache.");

            double originalZoom = zoom;
            zoom /= 4;
            board.InvalidateVisual();
            await Wait(() => contourCache.Count == 2);
            if (!(contourKey.Step > baseKey.Step))
                throw new Exception("Zoom did not reduce contour density.");
            zoom = originalZoom;
            board.InvalidateVisual();
            await board.Dispatcher.InvokeAsync(() => {}, DispatcherPriority.ApplicationIdle);
            if (contourRequest != null || !ReferenceEquals(first, lastContours))
                throw new Exception("Returning to the original zoom missed the cache.");

            // Start one request then supersede it with another interval.
            interval.Text = "3";
            await board.Dispatcher.InvokeAsync(() => {}, DispatcherPriority.ApplicationIdle);
            interval.Text = "4";
            await Wait(() => contourCache.ContainsKey((baseKey.Tier, 400)));
            if (contourCache.ContainsKey((baseKey.Tier, 300)))
                throw new Exception("A superseded contour job reached the cache.");

            ViewAs("Height");
            ground.z = ground.z.Select(z => z + 10).ToArray();
            RedrawTerrain();
            if (contourCache.Count != 0 || lastContours != null)
                throw new Exception("Terrain edits did not invalidate the cache.");
            if (!ground.z.SequenceEqual(originalSamples.Select(z => z + 10)))
                throw new Exception("Contour preview altered height samples.");

            ground.z = originalSamples;
            RedrawTerrain();
            interval.Text = "2";
            FitMap();
            ViewAs("Contours");
            await Wait(() => contourCache.Count > 0);
            Capture(Path.GetFileNameWithoutExtension(fixture) + "-contours");
            File.WriteAllText(fixture + ".log",
                $"PASS {ground.dx / 100} x {ground.dy / 100} m, {ground.w} x {ground.h} samples\n" +
                $"Cold {cold} ms, longest dispatcher tick gap {dispatcherGap} ms, 12 cached pans {pan.ElapsedMilliseconds} ms\n" +
                $"Nontransparent pixels by quarter {string.Join(", ", bands)}\n" +
                "PASS cache, zoom, superseded request, height revision, view switching, and unchanged input samples\n");
            Application.Current.Shutdown(0);
        } catch (Exception ex) {
            File.WriteAllText(Environment.GetCommandLineArgs().Last() + ".log", ex.ToString());
            Application.Current.Shutdown(1);
        } finally {
            heartbeat.Stop();
        }
    }
}