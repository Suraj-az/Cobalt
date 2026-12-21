using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Cobalt
{
    static class Review
    {
        internal static int Sample(int coordinate, int source, int target)
        {
            return (int)((2L * coordinate + 1) * source / (2L * target));
        }

        static byte[] Pixels(BitmapSource image)
        {
            var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var bytes = new byte[checked(image.PixelWidth * image.PixelHeight * 4)];
            converted.CopyPixels(bytes, image.PixelWidth * 4, 0);
            return bytes;
        }

        // Difference of the displayed channels, not scene-linear source values.
        internal static BitmapSource Difference(BitmapSource a, BitmapSource b)
        {
            int w = a.PixelWidth, h = a.PixelHeight, bw = b.PixelWidth, bh = b.PixelHeight;
            if ((long)w * h + (long)bw * bh > 24000000)
                throw new InvalidOperationException("Switch to previews for difference inspection.");
            byte[] x = Pixels(a), y = Pixels(b);
            for (int row = 0; row < h; row++)
            {
                int baseB = Sample(row, bh, h) * bw;
                for (int col = 0; col < w; col++)
                {
                    int i = (row * w + col) * 4, j = (baseB + Sample(col, bw, w)) * 4;
                    for (int c = 0; c < 3; c++) x[i+c] = (byte)Math.Abs(x[i+c] - y[j+c]);
                    x[i+3] = 255;
                }
            }
            var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, x, w * 4);
            image.Freeze();
            return image;
        }
    }

    public partial class MainUi
    {
        BitmapSource _left, _right;
        bool _calculating;
        int _pinFrame = -1;
        Seq _pinSequence;

        async void InspectFrame()
        {
            if (View == null || Engine == null || P.Job == null) return;
            int frame = (int)D(P.Job).First + Engine.Index;
            if (Engine.IsPlaying || !Engine.HasPicture) frame = -1;
            if (_pinFrame != frame || _pinSequence != D(P.Job))
            {
                _pinFrame = frame; _pinSequence = D(P.Job);
                View.ShowPins(frame < 0 ? new Point[0] : JobNotes(_pinSequence)
                    .Where(n => n.Frame == frame && n.HasPin).Select(n => new Point(n.X, n.Y)).ToArray());
            }
            bool ready = View.Mode == 3 && frame >= 0 && P.Cmp != null && P.Cmp.Engine.HasPicture &&
                D(P.Cmp.Job).First + P.Cmp.Engine.Index == frame;
            BitmapSource left = ready ? View.ImageA.Source as BitmapSource : null;
            BitmapSource right = ready ? View.ImageB.Source as BitmapSource : null;
            if (View.Mode == 3 && !ready)
            {
                View.DifferenceStatus.Text = "No matching picture at this frame";
                View.DifferenceStatus.Visibility = Visibility.Visible;
            }
            if (_left == left && _right == right) return;
            View.Difference.Source = null;
            if (_calculating) { _left = _right = null; return; }
            _left = left; _right = right;
            if (left == null || right == null || !left.IsFrozen || !right.IsFrozen) return;
            View.DifferenceStatus.Text = "Comparing…";
            View.DifferenceStatus.Visibility = Visibility.Visible;
            _calculating = true;
            try
            {
                var diff = await Task.Run(() => Review.Difference(left, right));
                if (View != null && Engine != null && View.Mode == 3 && !Engine.IsPlaying && left == View.ImageA.Source && right == View.ImageB.Source)
                {
                    View.Difference.Source = diff;
                    View.DifferenceStatus.Visibility = Visibility.Collapsed;
                }
                else _left = _right = null;
            }
            catch (Exception ex) { if (View != null) View.DifferenceStatus.Text = "Cannot compare frames. " + ex.Message; }
            finally { _calculating = false; }
        }

        void PinNote(object sender, MouseButtonEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Shift || View == null || Engine == null ||
                P.Job == null || !Engine.HasPicture) return;
            e.Handled = true;
            if (P.Cmp != null) { Toast("Close comparison to pin a note on the main image."); return; }
            Point p = e.GetPosition(View.ImageA);
            double x = p.X / View.ImageA.ActualWidth, y = p.Y / View.ImageA.ActualHeight;
            if (x >= 0 && x <= 1 && y >= 0 && y <= 1) AddPlayerNoteAt(x, y);
        }
    }
}
