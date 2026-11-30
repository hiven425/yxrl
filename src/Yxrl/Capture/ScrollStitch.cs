using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Yxrl.Capture;

internal enum StitchResult { Added, Unchanged, NoMatch, Limit, Rewound, Trimmed }

internal sealed class ScrollStitch(bool horizontal)
{
    internal const int MaximumAxis = 30_000, MaximumPixels = 36_000_000, SuperLongWarningAxis = 29_000;
    private readonly List<BitmapSource> strips = [];
    private readonly List<uint> fullSignatures = [];
    private uint[]? previous;
    private int crossSize;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public int ViewportLength { get; private set; }
    public int CurrentOffset { get; private set; }
    public bool LastMatched { get; private set; }
    public bool AutoCropOnReverse { get; set; }
    public int TotalLength => Horizontal ? Width : Height;
    public bool NearSuperLongLimit => TotalLength >= SuperLongWarningAxis;
    public IReadOnlyList<BitmapSource> Strips => strips;
    public BitmapSource? LastStrip => strips.Count > 0 ? strips[^1] : null;
    public bool Horizontal { get; } = horizontal;

    public StitchResult Append(BitmapSource frame)
    {
        int length = Horizontal ? frame.PixelWidth : frame.PixelHeight;
        int cross = Horizontal ? frame.PixelHeight : frame.PixelWidth;
        if (length < 32 || cross < 32)
            throw new ArgumentException("长截图选区至少需要 32 × 32 像素。");
        if ((long)length * cross > MaximumPixels)
            return StitchResult.Limit;
        var image = frame.Format == PixelFormats.Bgr32 ? frame : new FormatConvertedBitmap(frame, PixelFormats.Bgr32, null, 0);
        uint[] signature = Signature(image, length, cross);
        if (previous is null)
        {
            previous = signature;
            ViewportLength = length;
            crossSize = cross;
            fullSignatures.AddRange(signature);
            image.Freeze();
            strips.Add(image);
            Width = frame.PixelWidth;
            Height = frame.PixelHeight;
            CurrentOffset = 0;
            LastMatched = true;
            return StitchResult.Added;
        }
        if (ViewportLength != length || crossSize != cross)
            throw new ArgumentException("滚动期间的捕获尺寸发生变化。");
        if (previous.AsSpan().SequenceEqual(signature))
        {
            LastMatched = true;
            return StitchResult.Unchanged;
        }

        // 1. Forward stitch when currently positioned at the end of the stitched image.
        if (CurrentOffset + ViewportLength == TotalLength)
        {
            int offset = FindOffset(previous, signature);
            if (offset > 0)
                return AppendTail(image, signature, offset, length, cross);
        }

        // 2. Check if the current viewport matches an earlier position inside fullSignatures (rewind / scroll back).
        int historyPos = FindInHistory(fullSignatures, signature);
        if (historyPos >= 0)
        {
            int prevOffset = CurrentOffset;
            CurrentOffset = historyPos;
            previous = signature;
            LastMatched = true;
            int keepEnd = historyPos + ViewportLength;
            if (AutoCropOnReverse && keepEnd < TotalLength)
            {
                TrimToRange(0, keepEnd);
                return StitchResult.Trimmed;
            }
            return historyPos == prevOffset ? StitchResult.Unchanged : StitchResult.Rewound;
        }

        // 3. If rewound earlier and now jumped past the end, match against the trailing viewport of fullSignatures.
        if (CurrentOffset + ViewportLength < TotalLength && fullSignatures.Count >= ViewportLength)
        {
            var tail = fullSignatures.GetRange(fullSignatures.Count - ViewportLength, ViewportLength).ToArray();
            int tailOffset = FindOffset(tail, signature);
            if (tailOffset > 0)
                return AppendTail(image, signature, tailOffset, length, cross);
        }

        LastMatched = false;
        return StitchResult.NoMatch;
    }

    private StitchResult AppendTail(BitmapSource image, uint[] signature, int offset, int length, int cross)
    {
        int newLength = TotalLength + offset;
        if (newLength > MaximumAxis || (long)newLength * cross > MaximumPixels)
            return StitchResult.Limit;
        var part = new WriteableBitmap(new CroppedBitmap(image, Horizontal
            ? new Int32Rect(length - offset, 0, offset, cross)
            : new Int32Rect(0, length - offset, cross, offset)));
        part.Freeze();
        strips.Add(part);
        for (int i = length - offset; i < length; i++)
            fullSignatures.Add(signature[i]);
        previous = signature;
        Width = Horizontal ? newLength : cross;
        Height = Horizontal ? cross : newLength;
        CurrentOffset = newLength - ViewportLength;
        LastMatched = true;
        return StitchResult.Added;
    }

    public bool CropHead()
    {
        if (!LastMatched || CurrentOffset <= 0 || strips.Count == 0)
            return false;
        TrimToRange(CurrentOffset, TotalLength);
        return true;
    }

    public bool CropTail()
    {
        int keepEnd = CurrentOffset + ViewportLength;
        if (!LastMatched || keepEnd >= TotalLength || strips.Count == 0)
            return false;
        TrimToRange(0, keepEnd);
        return true;
    }

    private void TrimToRange(int keepStart, int keepEnd)
    {
        var updated = new List<BitmapSource>();
        int pos = 0;
        foreach (var strip in strips)
        {
            int len = Horizontal ? strip.PixelWidth : strip.PixelHeight;
            int interStart = Math.Max(pos, keepStart);
            int interEnd = Math.Min(pos + len, keepEnd);
            if (interEnd > interStart)
            {
                if (interStart == pos && interEnd == pos + len)
                {
                    updated.Add(strip);
                }
                else
                {
                    int localStart = interStart - pos;
                    int localLen = interEnd - interStart;
                    var cropped = new WriteableBitmap(new CroppedBitmap(strip, Horizontal
                        ? new Int32Rect(localStart, 0, localLen, crossSize)
                        : new Int32Rect(0, localStart, crossSize, localLen)));
                    cropped.Freeze();
                    updated.Add(cropped);
                }
            }
            pos += len;
        }
        strips.Clear();
        strips.AddRange(updated);

        int kept = keepEnd - keepStart;
        var slicedSigs = fullSignatures.GetRange(keepStart, kept);
        fullSignatures.Clear();
        fullSignatures.AddRange(slicedSigs);

        Width = Horizontal ? kept : crossSize;
        Height = Horizontal ? crossSize : kept;
        CurrentOffset = Math.Clamp(CurrentOffset - keepStart, 0, Math.Max(0, TotalLength - ViewportLength));
        if (CurrentOffset + ViewportLength <= fullSignatures.Count)
            previous = fullSignatures.GetRange(CurrentOffset, ViewportLength).ToArray();
    }

    private uint[] Signature(BitmapSource image, int length, int cross)
    {
        int stride = image.PixelWidth * 4;
        byte[] pixels = new byte[stride * image.PixelHeight];
        image.CopyPixels(pixels, stride, 0);
        var signature = new uint[length];
        int step = Math.Max(1, cross / 30);
        for (int along = 0; along < length; along++)
        {
            uint hash = 2166136261;
            for (int across = step / 2; across < cross; across += step)
            {
                int index = Horizontal ? across * stride + 4 * along : along * stride + 4 * across;
                uint color = (uint)((pixels[index] & 248) | (pixels[index + 1] & 248) << 8 | (pixels[index + 2] & 248) << 16);
                hash = unchecked((hash ^ color) * 16777619);
            }
            signature[along] = hash;
        }
        return signature;
    }

    private static int FindOffset(uint[] earlier, uint[] current)
    {
        int best = 0;
        double score = 0, alternative = 0;
        var detail = new HashSet<uint>();
        for (int offset = 1; offset <= earlier.Length - Math.Max(24, earlier.Length / 4); offset++)
        {
            int overlap = earlier.Length - offset;
            int matches = 0;
            detail.Clear();
            for (int i = 0; i < overlap; i++)
            {
                uint row = earlier[offset + i];
                if (row != current[i])
                    continue;
                matches++;
                if (detail.Count < 5) detail.Add(row);
            }
            if (detail.Count < 5)
                continue;
            double candidate = (double)matches / overlap;
            if (candidate > score)
            {
                (score, alternative) = (candidate, score);
                best = offset;
            }
            else
                alternative = Math.Max(alternative, candidate);
        }
        return score >= .91 && score - alternative >= .006 ? best : 0;
    }

    private static int FindInHistory(List<uint> history, uint[] current)
    {
        int len = current.Length;
        int limit = history.Count - len;
        if (limit < 0 || len < 24)
            return -1;
        int maxMisses = (int)Math.Floor(len * 0.09);
        int best = -1;
        double score = 0, alternative = 0;
        var detail = new HashSet<uint>();
        for (int pos = 0; pos <= limit; pos++)
        {
            int misses = 0, matches = 0;
            detail.Clear();
            for (int i = 0; i < len; i++)
            {
                uint row = history[pos + i];
                if (row != current[i])
                {
                    if (++misses > maxMisses)
                        break;
                    continue;
                }
                matches++;
                if (detail.Count < 5) detail.Add(row);
            }
            if (misses > maxMisses || detail.Count < 5)
                continue;
            double candidate = (double)matches / len;
            if (candidate > score)
            {
                (score, alternative) = (candidate, score);
                best = pos;
            }
            else
                alternative = Math.Max(alternative, candidate);
        }
        return score >= .91 && score - alternative >= .006 ? best : -1;
    }

    public BitmapSource Finish()
    {
        if (strips.Count == 0)
            throw new InvalidOperationException("没有可用的长截图。");
        var result = new WriteableBitmap(Width, Height, 96, 96, PixelFormats.Bgr32, null);
        int x = 0, y = 0;
        foreach (var strip in strips)
        {
            int stride = strip.PixelWidth * 4;
            var bytes = new byte[stride * strip.PixelHeight];
            strip.CopyPixels(bytes, stride, 0);
            result.WritePixels(new Int32Rect(0, 0, strip.PixelWidth, strip.PixelHeight), bytes, stride, x, y);
            if (Horizontal) x += strip.PixelWidth;
            else y += strip.PixelHeight;
        }
        result.Freeze();
        return result;
    }
}
