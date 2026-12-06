using System.Runtime.InteropServices.WindowsRuntime;
using CardStudio.Model;
using Windows.Graphics.Imaging;
using Windows.Media.FaceAnalysis;

namespace CardStudio.Render;

/// <summary>
/// "Fit the face": finds the face in an ID photo with Windows' own face detection (offline, part of Windows 10 and
/// 11), then zooms and moves the picture in its frame so the face is centred across and sits a little above the
/// middle, as on ID cards.
/// </summary>
public static class FaceFit
{
    public static bool Available
    {
        get { try { return FaceDetector.IsSupported; } catch { return false; } }
    }

    /// <summary>The largest face in a picture, as fractions of its width and height, or null when there is none.</summary>
    public static async Task<RectangleF?> FindFace(string dataUrl)
    {
        int comma = dataUrl.IndexOf(',');
        var bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
        using var stream = new MemoryStream(bytes).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        uint w = decoder.OrientedPixelWidth, h = decoder.OrientedPixelHeight;
        // detection needs no more than ~1000 px, and is much faster on a smaller picture
        double k = Math.Min(1.0, 1000.0 / Math.Max(w, h));
        var transform = new BitmapTransform { ScaledWidth = (uint)Math.Max(1, w * k), ScaledHeight = (uint)Math.Max(1, h * k), InterpolationMode = BitmapInterpolationMode.Fant };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Gray8, BitmapAlphaMode.Ignore, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        var detector = await FaceDetector.CreateAsync();
        var faces = await detector.DetectFacesAsync(bitmap);
        var face = faces.OrderByDescending(f => (long)f.FaceBox.Width * f.FaceBox.Height).FirstOrDefault();
        if (face == null) return null;
        float bw = bitmap.PixelWidth, bh = bitmap.PixelHeight;
        return new RectangleF(face.FaceBox.X / bw, face.FaceBox.Y / bh, face.FaceBox.Width / bw, face.FaceBox.Height / bh);
    }

    /// <summary>
    /// Frames a picture item on a face (fractions of the picture): the face box takes about 45 % of the frame's
    /// height, centred across, its centre at 42 % from the top. The picture still covers the whole frame.
    /// </summary>
    public static void Apply(Element el, Project project, RectangleF face, int imageW, int imageH)
    {
        // the frame in mm, so its shape is right whatever the card's shape
        double bw = el.W / Card.W * project.Width, bh = el.H / Card.H * project.Height;
        double iw = imageW, ih = imageH;
        double cover = Math.Max(bw / iw, bh / ih);
        double faceH = face.Height * ih;
        double zoom = Math.Clamp(0.45 * bh / (faceH * cover), 1, 8);
        double s = cover * zoom, dw = iw * s, dh = ih * s;
        double fx = (face.X + face.Width / 2) * iw * s, fy = (face.Y + face.Height / 2) * ih * s;
        // where the picture's corner sits: (frame − picture) / 2 × (1 + crop)
        double Crop(double frame, double picture, double centre, double target) =>
            Math.Abs(frame - picture) < 1e-6 ? 0 : Math.Clamp((target - centre) / ((frame - picture) / 2) - 1, -1, 1);
        el.Fit = "cover";
        el.CropZoom = zoom;
        el.CropX = Crop(bw, dw, fx, bw / 2);
        el.CropY = Crop(bh, dh, fy, bh * 0.42);
    }
}
