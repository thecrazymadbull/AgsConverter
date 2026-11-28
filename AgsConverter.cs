using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public class AviWriter
{
    FileStream fs;
    BinaryWriter bw;
    int w, h, fps;
    bool raw;
    long posAvih, posStrh, posMovi;
    List<long> idxOff = new List<long>();
    List<int> idxSize = new List<int>();
    int n, maxSz;
    bool closed;

    public int Frames { get { return n; } }

    void Fcc(string s) { bw.Write(Encoding.ASCII.GetBytes(s)); }

    public AviWriter(string path, int w, int h, int fps, bool raw)
    {
        this.w = w; this.h = h; this.fps = fps; this.raw = raw;
        fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        bw = new BinaryWriter(fs);
        Fcc("RIFF"); bw.Write((uint)0); Fcc("AVI ");
        Fcc("LIST"); bw.Write((uint)192); Fcc("hdrl");
        Fcc("avih"); bw.Write((uint)56);
        posAvih = fs.Position;
        bw.Write((uint)(1000000 / fps)); bw.Write((uint)0); bw.Write((uint)0); bw.Write((uint)0x10);
        bw.Write((uint)0); bw.Write((uint)0); bw.Write((uint)1); bw.Write((uint)0);
        bw.Write((uint)w); bw.Write((uint)h);
        bw.Write((uint)0); bw.Write((uint)0); bw.Write((uint)0); bw.Write((uint)0);
        Fcc("LIST"); bw.Write((uint)116); Fcc("strl");
        Fcc("strh"); bw.Write((uint)56);
        posStrh = fs.Position;
        Fcc("vids");
        if (raw) { bw.Write((uint)0); } else { Fcc("MJPG"); }
        bw.Write((uint)0);            // flags
        bw.Write((ushort)0);          // priority
        bw.Write((ushort)0);          // language
        bw.Write((uint)0);            // initial frames
        bw.Write((uint)1);            // scale
        bw.Write((uint)fps);          // rate
        bw.Write((uint)0);            // start
        bw.Write((uint)0);            // length (patched)
        bw.Write((uint)0);            // suggested buffer (patched)
        bw.Write((uint)0xFFFFFFFF);   // quality
        bw.Write((uint)0);            // sample size
        bw.Write((short)0); bw.Write((short)0); bw.Write((short)w); bw.Write((short)h);
        Fcc("strf"); bw.Write((uint)40);
        int stride = (w * 3 + 3) & ~3;
        bw.Write((uint)40); bw.Write((int)w); bw.Write((int)h);
        bw.Write((ushort)1); bw.Write((ushort)24);
        if (raw) { bw.Write((uint)0); bw.Write((uint)(stride * h)); }
        else { bw.Write((uint)0x47504A4D); bw.Write((uint)(w * h * 3)); }
        bw.Write((int)0); bw.Write((int)0); bw.Write((uint)0); bw.Write((uint)0);
        Fcc("LIST"); bw.Write((uint)0); Fcc("movi");
        posMovi = fs.Position - 4;
    }

    public void Add(byte[] data, int len)
    {
        long off = fs.Position - posMovi;
        Fcc(raw ? "00db" : "00dc");
        bw.Write((uint)len);
        bw.Write(data, 0, len);
        if ((len & 1) != 0) bw.Write((byte)0);
        idxOff.Add(off);
        idxSize.Add(len);
        n++;
        if (len > maxSz) maxSz = len;
    }

    public void Close(bool keep)
    {
        if (closed) return;
        closed = true;
        if (keep)
        {
            long moviEnd = fs.Position;
            Fcc("idx1"); bw.Write((uint)(16 * idxOff.Count));
            for (int i = 0; i < idxOff.Count; i++)
            {
                Fcc(raw ? "00db" : "00dc");
                bw.Write((uint)0x10); bw.Write((uint)idxOff[i]); bw.Write((uint)idxSize[i]);
            }
            long end = fs.Position;
            fs.Seek(4, SeekOrigin.Begin); bw.Write((uint)(end - 8));
            fs.Seek(posMovi - 4, SeekOrigin.Begin); bw.Write((uint)(moviEnd - posMovi));
            fs.Seek(posAvih + 16, SeekOrigin.Begin); bw.Write((uint)n);
            fs.Seek(posAvih + 28, SeekOrigin.Begin); bw.Write((uint)maxSz);
            fs.Seek(posStrh + 32, SeekOrigin.Begin); bw.Write((uint)n);
            fs.Seek(posStrh + 36, SeekOrigin.Begin); bw.Write((uint)maxSz);
        }
        bw.Flush();
        fs.Close();
    }
}

public static class AgsDecoder
{
    static readonly int[] TDX = { 0, -1, -3, -2, -1, 0, 1, 2 };
    static readonly int[] TDY = { 0, 0, -1, -1, -1, -1, -1, -1 };

    // Decodes one bit-packed frame stream (the game's routine at 0x402790).
    // c is a BGR canvas of w*h*3 bytes that persists between frames. Returns bytes consumed.
    public static int Decode(byte[] s, int pos, int w, int h, byte[] c, int x1, int y1, int x2, int y2)
    {
        int start = pos;
        for (int y = y1; y < y2; y++)
        {
            int i = (y * w + x1) * 3;
            int end = (y * w + x2) * 3;
            while (i < end)
            {
                int b = s[pos++];
                if ((b & 0x80) != 0)
                {
                    if ((b & 0x40) == 0)
                    {
                        int b2 = s[pos];
                        int b3 = s[pos + 1];
                        pos += 2;
                        c[i] = (byte)(((b << 2) & 0xFF) | ((b2 & 1) << 1));
                        c[i + 1] = (byte)(b2 & 0xFE);
                        c[i + 2] = (byte)b3;
                    }
                    else
                    {
                        int j = (i >= 3) ? i - 3 : 0;
                        c[i] = (byte)(c[j] + 2 * (((b >> 4) & 3) + 0x7F));
                        c[i + 1] = (byte)(c[j + 1] + 2 * (((b >> 2) & 3) + 0x7F));
                        c[i + 2] = (byte)(c[j + 2] + 2 * ((b & 3) + 0x7F));
                    }
                    i += 3;
                }
                else
                {
                    int cnt = b & 15;
                    int code = b >> 4;
                    if (cnt == 0)
                    {
                        cnt = s[pos++] + 15;
                        if (cnt == 0x10E)
                        {
                            int d;
                            do { d = s[pos++]; cnt += d; } while (d == 0xFF);
                        }
                    }
                    int len3 = cnt * 3;
                    if (i + len3 > end) throw new InvalidDataException("pixel run crosses the end of a row (row " + y + ")");
                    if (code != 0)
                    {
                        int srcIdx = i + (TDY[code] * w + TDX[code]) * 3;
                        if (srcIdx < 0) throw new InvalidDataException("copy from outside the image (row " + y + ")");
                        for (int k = 0; k < len3; k++) c[i + k] = c[srcIdx + k];
                    }
                    i += len3;
                }
            }
        }
        return pos - start;
    }
}

public static class AgsCrypt
{
    // The game files are scrambled with a 512-byte key that repeats from the start of each entry.
    static readonly string KeyHex = string.Concat(new string[] {
        "115aa3ec357ec71059a2eb347dc60f58a1ea337cc50e57a0e9327bc40d569fe8317ac30c559ee73079c20b549de62f78c10a539ce52e77c009529be42d76bf08",
        "519ae32c75be075099e22b74bd064f98e12a73bc054e97e02972bb044d96df2871ba034c95de2770b9024b94dd266fb8014a93dc256eb7004992db246db6ff48",
        "91da236cb5fe4790d9226bb4fd468fd8216ab3fc458ed72069b2fb448dd61f68b1fa438cd51e67b0f9428bd41d66aff8418ad31c65aef74089d21b64adf63f88",
        "d11a63acf53e87d01962abf43d86cf1861aaf33c85ce1760a9f23b84cd165fa8f13a83cc155ea7f03982cb145da6ef3881ca135ca5ee3780c9125ba4ed367fc8",
        "115aa3ec357ec71059a2eb347dc60f58a1ea337cc50e57a0e9327bc40d569fe8317ac30c559ee73079c20b549de62f78c10a539ce52e77c009529be42d76bf08",
        "519ae32c75be075099e22b74bd064f98e12a73bc054e97e02972bb044d96df2871ba034c95de2770b9024b94dd266fb8014a93dc256eb7004992db246db6ff48",
        "91da236cb5fe4790d9226bb4fd468fd8216ab3fc458ed72069b2fb448dd61f68b1fa438cd51e67b0f9428bd41d66aff8418ad31c65aef74089d21b64adf63f88",
        "d11a63acf53e87d01962abf43d86cf1861aaf33c85ce1760a9f23b84cd165fa8f13a83cc155ea7f03982cb145da6ef3881ca135ca5ee3780c9125ba4ed367fc8"
    });
    static byte[] key;

    static byte[] Key()
    {
        if (key == null)
        {
            key = new byte[512];
            for (int i = 0; i < 512; i++) key[i] = Convert.ToByte(KeyHex.Substring(i * 2, 2), 16);
        }
        return key;
    }

    static bool TableLooksValid(byte[] b)
    {
        if (b.Length < 8) return false;
        int v = b[0] | (b[1] << 8) | (b[2] << 16) | (b[3] << 24);
        if (v < 8 || (v % 4) != 0 || v > b.Length) return false;
        int first = b[4] | (b[5] << 8) | (b[6] << 16) | (b[7] << 24);
        return first >= v && first <= b.Length;
    }

    // Unscrambles the entry in place. Entries that are already readable are left alone.
    public static bool Decrypt(byte[] e)
    {
        if (TableLooksValid(e)) return true;
        byte[] k = Key();
        for (int i = 0; i < e.Length; i++) e[i] ^= k[i & 511];
        return TableLooksValid(e);
    }
}

public static class AgsConverter
{
    public static string LogPath;

    public static Action<string> Output;
    public static Action<int, int> FrameProgress;
    public static Action<int, int> EntryProgress;
    public static volatile bool Cancel;

    static void Log(string s)
    {
        if (Output != null) Output(s);
        try { File.AppendAllText(LogPath, s + "\r\n"); } catch (Exception) { }
    }

    static int U16(byte[] b, int o) { return b[o] | (b[o + 1] << 8); }
    static int U32(byte[] b, int o) { return b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24); }

    static ImageCodecInfo JpegCodec()
    {
        foreach (ImageCodecInfo ci in ImageCodecInfo.GetImageEncoders())
            if (ci.MimeType == "image/jpeg") return ci;
        return null;
    }

    static byte[] EncodeJpeg(byte[] canvas, int w, int h, ImageCodecInfo codec, EncoderParameters ep)
    {
        Bitmap bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        try
        {
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            for (int y = 0; y < h; y++)
                Marshal.Copy(canvas, y * w * 3, new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), w * 3);
            bmp.UnlockBits(bd);
            MemoryStream ms = new MemoryStream();
            bmp.Save(ms, codec, ep);
            return ms.ToArray();
        }
        finally { bmp.Dispose(); }
    }

    static byte[] EncodeRaw(byte[] canvas, int w, int h)
    {
        int stride = (w * 3 + 3) & ~3;
        byte[] o = new byte[stride * h];
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(canvas, y * w * 3, o, (h - 1 - y) * stride, w * 3);
        return o;
    }

    // Converts one animation entry (frame-offset table + frames) to an AVI. Returns frames written.
    static int ConvertEntry(byte[] e, string outPath, int fps, int quality, bool lossless)
    {
        if (e.Length < 8) throw new InvalidDataException("entry too small");
        int V = U32(e, 0);
        if (V < 4 || (V % 4) != 0 || V > e.Length) throw new InvalidDataException("bad frame table size " + V + " (not an AGS animation?)");
        int n = V / 4;
        int[] offs = new int[n];
        for (int i = 0; i < n; i++) offs[i] = U32(e, i * 4);

        ImageCodecInfo codec = null; EncoderParameters ep = null;
        if (!lossless)
        {
            codec = JpegCodec();
            ep = new EncoderParameters(1);
            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
        }

        byte[] canvas = null, backup = null, last = null;
        int W = 0, H = 0, written = 0, errors = 0, unsupported = 0, resized = 0;
        Dictionary<int, int> types = new Dictionary<int, int>();
        AviWriter aw = null;
        string part = outPath + ".part";
        bool ok = false;
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            for (int f = 0; f < n; f++)
            {
                if (Cancel) throw new OperationCanceledException();
                int o = offs[f];
                bool changed = false;
                if (o < 0 || o >= e.Length)
                {
                    errors++;
                    Log("    frame " + f + ": offset " + o + " is outside the data");
                }
                else
                {
                    int ty = e[o];
                    if (!types.ContainsKey(ty)) types[ty] = 0;
                    types[ty]++;
                    if (ty == 1)
                    {
                        // repeat the previous picture
                    }
                    else if ((ty & 0x10) != 0)
                    {
                        try
                        {
                            int fw = U16(e, o + 1), fh = U16(e, o + 3);
                            if (fw < 1 || fh < 1 || fw > 8192 || fh > 8192) throw new InvalidDataException("odd frame size " + fw + "x" + fh);
                            if (canvas == null)
                            {
                                W = fw; H = fh;
                                canvas = new byte[W * H * 3];
                                backup = new byte[W * H * 3];
                                aw = new AviWriter(part, W, H, fps, lossless);
                            }
                            else if (fw != W || fh != H)
                            {
                                resized++;
                                throw new InvalidDataException("frame size changed to " + fw + "x" + fh + " (video is " + W + "x" + H + ")");
                            }
                            int p = o + 5;
                            int x1 = 0, y1 = 0, x2 = W, y2 = H;
                            if ((ty & 2) != 0)
                            {
                                x1 = U16(e, p); y1 = U16(e, p + 2); x2 = U16(e, p + 4); y2 = U16(e, p + 6);
                                p += 8;
                                if (x1 > x2 || y1 > y2 || x2 > W || y2 > H) throw new InvalidDataException("bad update rectangle");
                            }
                            Buffer.BlockCopy(canvas, 0, backup, 0, canvas.Length);
                            try
                            {
                                AgsDecoder.Decode(e, p, W, H, canvas, x1, y1, x2, y2);
                                changed = true;
                            }
                            catch (Exception)
                            {
                                Buffer.BlockCopy(backup, 0, canvas, 0, canvas.Length);
                                throw;
                            }
                        }
                        catch (Exception ex)
                        {
                            errors++;
                            Log("    frame " + f + " (type 0x" + ty.ToString("x2") + "): " + ex.Message + " - repeated previous picture");
                        }
                    }
                    else
                    {
                        unsupported++;
                        if (unsupported <= 3) Log("    frame " + f + ": unsupported frame type 0x" + ty.ToString("x2") + " - repeated previous picture");
                    }
                }
                if (canvas == null) continue; // nothing decoded yet
                if (changed || last == null)
                {
                    last = lossless ? EncodeRaw(canvas, W, H) : EncodeJpeg(canvas, W, H, codec, ep);
                }
                aw.Add(last, last.Length);
                written++;
                if ((f % 10) == 0 && FrameProgress != null) FrameProgress(f + 1, n);
            }
            ok = (written > 0);
        }
        finally
        {
            if (aw != null) aw.Close(ok);
        }
        StringBuilder tb = new StringBuilder();
        foreach (KeyValuePair<int, int> kv in types) tb.Append("0x" + kv.Key.ToString("x2") + "x" + kv.Value + " ");
        if (ok)
        {
            if (File.Exists(outPath)) File.Delete(outPath);
            File.Move(part, outPath);
            long sz = new FileInfo(outPath).Length;
            Log("    done: " + written + " frames " + W + "x" + H + ", " + (sz / 1048576) + " MB, " + (sw.ElapsedMilliseconds / 1000) + " s  [frame types: " + tb.ToString().Trim() + "]" +
                (errors + unsupported > 0 ? "  [" + errors + " bad frames, " + unsupported + " unsupported]" : ""));
        }
        else
        {
            if (File.Exists(part)) File.Delete(part);
            Log("    FAILED: no frames could be decoded [frame types: " + tb.ToString().Trim() + "]");
        }
        return ok ? written : 0;
    }

    static string SafeName(string name)
    {
        StringBuilder sb = new StringBuilder();
        foreach (char ch in name)
            sb.Append(Path.GetInvalidFileNameChars().Length > 0 && Array.IndexOf(Path.GetInvalidFileNameChars(), ch) >= 0 ? '_' : ch);
        return sb.ToString();
    }

    public static string Describe(string input)
    {
        using (FileStream fs = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            byte[] h = new byte[6];
            int got = fs.Read(h, 0, 6);
            if (got == 6 && h[0] == 'p' && h[1] == 'a' && h[2] == 'c' && h[3] == 'k')
                return "archive:" + U16(h, 4);
            return "entry";
        }
    }

    public static void Run(string input, string outDir, string filter, int fps, int quality, bool lossless)
    {
        Directory.CreateDirectory(outDir);
        LogPath = Path.Combine(outDir, "convert_log.txt");
        Cancel = false;
        Log("---- " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  [converter v2, unscrambles files]  input: " + input + "  fps " + fps + "  " + (lossless ? "lossless" : "jpeg q" + quality));
        int okCount = 0, failCount = 0, skipCount = 0;
        using (FileStream fs = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            byte[] hd = new byte[6];
            int got = fs.Read(hd, 0, 6);
            bool isPack = (got == 6 && hd[0] == 'p' && hd[1] == 'a' && hd[2] == 'c' && hd[3] == 'k');
            List<string> names = new List<string>();
            List<long> offs = new List<long>();
            List<long> sizes = new List<long>();
            if (isPack)
            {
                int count = U16(hd, 4);
                byte[] tab = new byte[count * 24];
                fs.Seek(6, SeekOrigin.Begin);
                int r = 0;
                while (r < tab.Length) { int k = fs.Read(tab, r, tab.Length - r); if (k <= 0) break; r += k; }
                for (int i = 0; i < count; i++)
                {
                    int b = i * 24;
                    int len = 0;
                    while (len < 16 && tab[b + len] != 0) len++;
                    string nm = Encoding.ASCII.GetString(tab, b, len);
                    long off = (uint)U32(tab, b + 16);
                    long sz = (uint)U32(tab, b + 20);
                    names.Add(nm); offs.Add(off); sizes.Add(sz);
                }
            }
            else
            {
                names.Add(Path.GetFileName(input)); offs.Add(0); sizes.Add(fs.Length);
            }
            Log("found " + names.Count + " animation(s)" + (isPack ? " in archive" : " (single file)"));
            for (int i = 0; i < names.Count; i++)
            {
                if (Cancel) { Log("Stopped."); break; }
                string nm = names[i];
                if (EntryProgress != null) EntryProgress(i, names.Count);
                if (!string.IsNullOrEmpty(filter) && nm.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) { continue; }
                string outName = SafeName(Path.GetFileNameWithoutExtension(nm)) + ".avi";
                string outPath = Path.Combine(outDir, outName);
                Log("[" + (i + 1) + "/" + names.Count + "] " + nm + "  (" + (sizes[i] / 1048576) + " MB) -> " + outName);
                if (File.Exists(outPath) && new FileInfo(outPath).Length > 0) { Log("    already exists, skipped"); skipCount++; continue; }
                try
                {
                    if (offs[i] + sizes[i] > fs.Length) throw new InvalidDataException("entry runs past the end of the file");
                    byte[] e = new byte[sizes[i]];
                    fs.Seek(offs[i], SeekOrigin.Begin);
                    int r = 0;
                    while (r < e.Length) { int k = fs.Read(e, r, e.Length - r); if (k <= 0) break; r += k; }
                    if (!AgsCrypt.Decrypt(e)) throw new InvalidDataException("could not unscramble this entry (unknown key or not an AGS animation)");
                    int frames = ConvertEntry(e, outPath, fps, quality, lossless);
                    if (frames > 0) okCount++; else failCount++;
                }
                catch (OperationCanceledException)
                {
                    try { File.Delete(outPath + ".part"); } catch (Exception) { }
                    Log("Stopped.");
                    break;
                }
                catch (Exception ex)
                {
                    failCount++;
                    Log("    ERROR: " + ex.Message);
                }
            }
        }
        Log("finished: " + okCount + " converted, " + skipCount + " skipped, " + failCount + " failed");
    }
}

public class MainForm : Form
{
    TextBox tbInput, tbOutput, tbFilter, tbLog;
    Button bInput, bOutput, bStart, bStop, bOpen;
    NumericUpDown nFps, nQuality;
    CheckBox cbLossless;
    ProgressBar pbAll, pbFrames;
    Label lblStatus;
    Thread worker;
    bool outputChosenByUser;

    public MainForm(string startFile)
    {
        Text = "AGS Animation Converter";
        ClientSize = new Size(720, 560);
        MinimumSize = new Size(640, 520);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;
        DragEnter += OnDragEnter;
        DragDrop += OnDragDrop;

        Label l1 = new Label(); l1.Text = "Game file (mov.dat or a single .ani) - or drag it onto this window:";
        l1.AutoSize = true; l1.Location = new Point(15, 12); Controls.Add(l1);
        tbInput = new TextBox(); tbInput.ReadOnly = true; tbInput.Location = new Point(15, 34); tbInput.Size = new Size(580, 24);
        tbInput.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; Controls.Add(tbInput);
        bInput = new Button(); bInput.Text = "Choose..."; bInput.Location = new Point(605, 32); bInput.Size = new Size(100, 28);
        bInput.Anchor = AnchorStyles.Top | AnchorStyles.Right; bInput.Click += OnChooseInput; Controls.Add(bInput);

        Label l2 = new Label(); l2.Text = "Save videos in:";
        l2.AutoSize = true; l2.Location = new Point(15, 68); Controls.Add(l2);
        tbOutput = new TextBox(); tbOutput.ReadOnly = true; tbOutput.Location = new Point(15, 90); tbOutput.Size = new Size(580, 24);
        tbOutput.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; Controls.Add(tbOutput);
        bOutput = new Button(); bOutput.Text = "Change..."; bOutput.Location = new Point(605, 88); bOutput.Size = new Size(100, 28);
        bOutput.Anchor = AnchorStyles.Top | AnchorStyles.Right; bOutput.Click += OnChooseOutput; Controls.Add(bOutput);

        Label l3 = new Label(); l3.Text = "Only names containing:"; l3.AutoSize = true; l3.Location = new Point(15, 128); Controls.Add(l3);
        tbFilter = new TextBox(); tbFilter.Location = new Point(15, 148); tbFilter.Size = new Size(150, 24); Controls.Add(tbFilter);
        Label l4 = new Label(); l4.Text = "(empty = all)"; l4.AutoSize = true; l4.Location = new Point(170, 152); Controls.Add(l4);

        Label l5 = new Label(); l5.Text = "Frames per second:"; l5.AutoSize = true; l5.Location = new Point(280, 128); Controls.Add(l5);
        nFps = new NumericUpDown(); nFps.Minimum = 1; nFps.Maximum = 60; nFps.Value = 24; nFps.Location = new Point(280, 148); nFps.Size = new Size(70, 24); Controls.Add(nFps);
        Label l6 = new Label(); l6.Text = "JPEG quality:"; l6.AutoSize = true; l6.Location = new Point(380, 128); Controls.Add(l6);
        nQuality = new NumericUpDown(); nQuality.Minimum = 1; nQuality.Maximum = 100; nQuality.Value = 95; nQuality.Location = new Point(380, 148); nQuality.Size = new Size(70, 24); Controls.Add(nQuality);
        cbLossless = new CheckBox(); cbLossless.Text = "Lossless (huge files)"; cbLossless.AutoSize = true; cbLossless.Location = new Point(480, 150); Controls.Add(cbLossless);

        bStart = new Button(); bStart.Text = "Convert"; bStart.Location = new Point(15, 190); bStart.Size = new Size(140, 36);
        bStart.Enabled = false; bStart.Click += OnStart; Controls.Add(bStart);
        bStop = new Button(); bStop.Text = "Stop"; bStop.Location = new Point(165, 190); bStop.Size = new Size(100, 36);
        bStop.Enabled = false; bStop.Click += OnStop; Controls.Add(bStop);
        bOpen = new Button(); bOpen.Text = "Open video folder"; bOpen.Location = new Point(275, 190); bOpen.Size = new Size(150, 36);
        bOpen.Enabled = false; bOpen.Click += OnOpenFolder; Controls.Add(bOpen);

        pbAll = new ProgressBar(); pbAll.Location = new Point(15, 238); pbAll.Size = new Size(690, 18);
        pbAll.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; Controls.Add(pbAll);
        pbFrames = new ProgressBar(); pbFrames.Location = new Point(15, 262); pbFrames.Size = new Size(690, 10);
        pbFrames.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; Controls.Add(pbFrames);
        lblStatus = new Label(); lblStatus.Text = "Choose a game file to begin."; lblStatus.Location = new Point(15, 280); lblStatus.Size = new Size(690, 20);
        lblStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; Controls.Add(lblStatus);

        tbLog = new TextBox(); tbLog.Multiline = true; tbLog.ReadOnly = true; tbLog.ScrollBars = ScrollBars.Vertical;
        tbLog.Font = new Font("Consolas", 9f); tbLog.Location = new Point(15, 306); tbLog.Size = new Size(690, 240);
        tbLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right; Controls.Add(tbLog);

        FormClosing += OnClosing;
        if (!string.IsNullOrEmpty(startFile)) SetInput(startFile);
    }

    void SetInput(string path)
    {
        if (!File.Exists(path)) return;
        tbInput.Text = path;
        if (!outputChosenByUser) tbOutput.Text = Path.Combine(Path.GetDirectoryName(path), "mov_videos");
        bStart.Enabled = (worker == null);
        lblStatus.Text = "Ready. Press Convert.";
    }

    void OnDragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
    }

    void OnDragDrop(object sender, DragEventArgs e)
    {
        if (worker != null) return;
        string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
        if (files != null && files.Length > 0) SetInput(files[0]);
    }

    void OnChooseInput(object sender, EventArgs e)
    {
        using (OpenFileDialog d = new OpenFileDialog())
        {
            d.Title = "Choose mov.dat (or a .ani file)";
            d.Filter = "Game files (*.dat;*.ani)|*.dat;*.ani|All files (*.*)|*.*";
            if (d.ShowDialog(this) == DialogResult.OK) SetInput(d.FileName);
        }
    }

    void OnChooseOutput(object sender, EventArgs e)
    {
        using (FolderBrowserDialog d = new FolderBrowserDialog())
        {
            d.Description = "Choose where the videos should be saved";
            if (d.ShowDialog(this) == DialogResult.OK) { tbOutput.Text = d.SelectedPath; outputChosenByUser = true; }
        }
    }

    void OnOpenFolder(object sender, EventArgs e)
    {
        try
        {
            if (Directory.Exists(tbOutput.Text)) System.Diagnostics.Process.Start("explorer.exe", "\"" + tbOutput.Text + "\"");
        }
        catch (Exception) { }
    }

    void OnStop(object sender, EventArgs e)
    {
        AgsConverter.Cancel = true;
        bStop.Enabled = false;
        lblStatus.Text = "Stopping...";
    }

    void OnClosing(object sender, FormClosingEventArgs e)
    {
        if (worker != null) AgsConverter.Cancel = true;
    }

    void Post(MethodInvoker action)
    {
        try
        {
            if (!IsDisposed && IsHandleCreated) BeginInvoke(action);
        }
        catch (Exception) { }
    }

    void AppendLog(string s)
    {
        tbLog.AppendText(s + "\r\n");
    }

    void SetBusy(bool busy)
    {
        bInput.Enabled = !busy; bOutput.Enabled = !busy; tbFilter.Enabled = !busy;
        nFps.Enabled = !busy; nQuality.Enabled = !busy; cbLossless.Enabled = !busy;
        bStart.Enabled = !busy && tbInput.Text.Length > 0;
        bStop.Enabled = busy;
    }

    void OnStart(object sender, EventArgs e)
    {
        string input = tbInput.Text;
        string outDir = tbOutput.Text;
        string filter = tbFilter.Text.Trim();
        int fps = (int)nFps.Value;
        int quality = (int)nQuality.Value;
        bool lossless = cbLossless.Checked;
        if (!File.Exists(input)) { MessageBox.Show(this, "That file can't be found any more.", "AGS Animation Converter"); return; }

        tbLog.Clear();
        pbAll.Value = 0; pbFrames.Value = 0;
        SetBusy(true);
        bOpen.Enabled = false;
        lblStatus.Text = "Working...";

        AgsConverter.Cancel = false;
        AgsConverter.Output = delegate(string line) { Post(delegate { AppendLog(line); }); };
        AgsConverter.EntryProgress = delegate(int i, int total)
        {
            Post(delegate
            {
                pbAll.Maximum = Math.Max(1, total);
                pbAll.Value = Math.Min(pbAll.Maximum, i);
                lblStatus.Text = "File " + (i + 1) + " of " + total;
            });
        };
        AgsConverter.FrameProgress = delegate(int f, int n)
        {
            Post(delegate
            {
                pbFrames.Maximum = Math.Max(1, n);
                pbFrames.Value = Math.Min(pbFrames.Maximum, f);
            });
        };

        worker = new Thread(delegate()
        {
            string error = null;
            try { AgsConverter.Run(input, outDir, filter, fps, quality, lossless); }
            catch (Exception ex) { error = ex.Message; }
            Post(delegate
            {
                if (error != null) AppendLog("ERROR: " + error);
                worker = null;
                SetBusy(false);
                pbAll.Value = pbAll.Maximum;
                pbFrames.Value = 0;
                bOpen.Enabled = Directory.Exists(outDir);
                lblStatus.Text = (error != null) ? "Stopped because of an error - see the log below." : "Finished. Videos are in the folder above.";
            });
        });
        worker.IsBackground = true;
        worker.Start();
    }

    [STAThread]
    public static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm(args.Length > 0 ? args[0] : null));
    }
}
