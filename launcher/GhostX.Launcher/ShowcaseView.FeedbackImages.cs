using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GhostX.Launcher;

/// <summary>
/// 피드백 게시판 사진 첨부 (사용자 요청 2026-12-04, 마이그레이션 037 — 서버 FeedbackEndpoints CreateForm · AddImages · GetImage · DeleteImage).
/// 규칙(서버와 같은 값): 글 하나에 4장 · 한 장 3MB · PNG/JPEG/GIF. 큰 사진(3MB 초과 또는 긴 변 2560px 초과)은 올리기 전에 긴 변 1920px JPEG(품질 85)로 줄임 —
/// 서버가 VM 한 대라 DB 용량을 아낌. 그래도 3MB 를 넘으면 그 파일은 받지 않고 이유를 보여 줌.
/// 글 보기 = 본문 아래에 올린 순서로 그림, 글쓰기 · 수정 = [사진 추가] + 작은 그림 칸(× 로 빼기).
/// </summary>
public sealed partial class ShowcaseView
{
    const int FbImageMax = 4, FbImageBytesMax = 3 * 1024 * 1024;   // 서버 FeedbackEndpoints.ImageMax · ImageBytesMax 와 같은 값
    const int FbImageKeepSide = 2560, FbImageShrinkSide = 1920;

    static string? FbImageMime(byte[] b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8') return "image/gif";
        return null;
    }

    /// <summary>고른 파일 → 올릴 그림 (필요하면 줄임). 못 쓰면 null + error</summary>
    static LauncherApi.ImageFile? FbPrepareImage(string path, out string? error)
    {
        error = null;
        var name = Path.GetFileName(path);
        byte[] raw;
        try { raw = File.ReadAllBytes(path); }
        catch (Exception e) { error = $"{name}: 파일을 읽지 못했습니다 ({e.Message})"; return null; }
        BitmapFrame frame;
        try
        {
            using var ms = new MemoryStream(raw);
            frame = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        }
        catch (Exception) { error = $"{name}: 그림 파일이 아니거나 읽을 수 없습니다 (PNG · JPEG · GIF)"; return null; }

        var mime = FbImageMime(raw);
        int w = frame.PixelWidth, h = frame.PixelHeight;
        if (mime != null && raw.Length <= FbImageBytesMax && Math.Max(w, h) <= FbImageKeepSide) return new(name, raw, mime);

        // 줄이기: 긴 변 1920px, 흰 바탕 위에 그려 JPEG (투명 PNG 가 검게 되지 않게)
        double s = Math.Min(1.0, (double)FbImageShrinkSide / Math.Max(1, Math.Max(w, h)));
        int tw = Math.Max(1, (int)Math.Round(w * s)), th = Math.Max(1, (int)Math.Round(h * s));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, tw, th));
            dc.DrawImage(frame, new Rect(0, 0, tw, th));
        }
        var rtb = new RenderTargetBitmap(tw, th, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new JpegBitmapEncoder { QualityLevel = 85 };
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var outMs = new MemoryStream();
        enc.Save(outMs);
        var jpg = outMs.ToArray();
        if (jpg.Length > FbImageBytesMax) { error = $"{name}: 줄여도 {FbImageBytesMax / (1024 * 1024)}MB 를 넘습니다"; return null; }
        LauncherEnv.Info($"피드백 사진 줄임: {name} {w}×{h} {raw.Length / 1024}KB → {tw}×{th} JPEG {jpg.Length / 1024}KB");
        return new(Path.ChangeExtension(name, ".jpg"), jpg, "image/jpeg");
    }

    /// <summary>받은 바이트 → 화면용 그림 (못 읽으면 null)</summary>
    static BitmapImage? FbDecode(byte[] data, int decodeWidth = 0)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
            bi.StreamSource = new MemoryStream(data);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch (Exception) { return null; }
    }

    /// <summary>글 보기: 본문 아래 그림들 (올린 순). 하나씩 받아 자리를 채움 — 실패한 칸은 빨간 글자 + launcher.log</summary>
    async Task FbShowImagesAsync(Panel host, long postId, IReadOnlyList<long> ids)
    {
        if (ids.Count == 0) return;
        var slots = new List<ContentControl>();
        foreach (var _ in ids)
        {
            var slot = new ContentControl { Content = FbStatus("사진 불러오는 중…"), Margin = new Thickness(4, 0, 4, 12), HorizontalAlignment = HorizontalAlignment.Left };
            slots.Add(slot);
            host.Children.Add(slot);
        }
        var tok = await _token();
        for (int i = 0; i < ids.Count; i++)
        {
            var slot = slots[i];
            if (tok == null) { slot.Content = FbStatus("로그인 정보를 확인하지 못해 사진을 못 불러왔습니다.", "SError"); continue; }
            var r = await _api!.FeedbackImageAsync(tok, ids[i]);
            var bmp = r.Ok ? FbDecode(r.Value!) : null;
            if (bmp == null)
            {
                var why = r.Ok ? "그림을 읽지 못함" : r.Message;
                LauncherEnv.Error($"피드백 글 {postId} 사진 {ids[i]} 불러오기 실패: {why}");
                slot.Content = FbStatus($"사진을 불러오지 못했습니다: {why}", "SError");
                continue;
            }
            var img = new Image { Source = bmp, Stretch = Stretch.Uniform, MaxWidth = Math.Min(bmp.PixelWidth, 900), MaxHeight = 640, HorizontalAlignment = HorizontalAlignment.Left };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            slot.Content = new Border { BorderBrush = B("SLine"), BorderThickness = new Thickness(1), Child = img };
        }
    }

    /// <summary>글쓰기 · 수정 폼의 사진 칸 상태</summary>
    sealed class FbAttach
    {
        /// <summary>이미 올라가 있는 그림 (수정 폼) — 번호 · 작은 그림(받으면)</summary>
        public readonly List<(long Id, BitmapImage? Thumb)> Existing = new();
        public readonly List<long> Removed = new();
        public readonly List<(LauncherApi.ImageFile File, BitmapImage? Thumb)> Added = new();
        public int Count => Existing.Count + Added.Count;
    }

    /// <summary>폼 안 사진 칸: [사진 추가] · 안내 · 작은 그림 줄(× 로 빼기). 수정 폼이면 기존 그림을 받아 채움</summary>
    UIElement FbAttachEditor(FbAttach att, LauncherApi.FeedbackPost? post, TextBlock msg)
    {
        var box = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(Label("사진", 14, "SInk2"));
        var hint = Label($"  PNG · JPEG · GIF, 글 하나에 {FbImageMax}장 · 한 장 {FbImageBytesMax / (1024 * 1024)}MB (큰 사진은 줄여서 올림)", 12, "SMuted");
        hint.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(hint);
        box.Children.Add(head);
        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        box.Children.Add(row);
        var add = new Button { Style = Res<Style>("SSecondary"), Content = "사진 추가", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        box.Children.Add(add);

        void Redraw()
        {
            row.Children.Clear();
            foreach (var (id, thumb) in att.Existing.ToList())
                row.Children.Add(FbThumb(thumb, () => { att.Existing.RemoveAll(x => x.Id == id); att.Removed.Add(id); Redraw(); }));
            foreach (var item in att.Added.ToList())
                row.Children.Add(FbThumb(item.Thumb, () => { att.Added.Remove(item); Redraw(); }));
            add.IsEnabled = att.Count < FbImageMax;
        }

        add.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "첨부할 사진 고르기", Filter = "그림 (PNG · JPEG · GIF)|*.png;*.jpg;*.jpeg;*.gif", Multiselect = true };
            if (dlg.ShowDialog() != true) return;
            var errors = new List<string>();
            foreach (var path in dlg.FileNames)
            {
                if (att.Count >= FbImageMax) { errors.Add($"사진은 글 하나에 {FbImageMax}장까지 올릴 수 있습니다."); break; }
                var f = FbPrepareImage(path, out var err);
                if (f == null) { errors.Add(err!); LauncherEnv.Error($"피드백 사진 고르기 실패: {err}"); continue; }
                att.Added.Add((f, FbDecode(f.Data, 240)));
            }
            msg.Text = string.Join("\n", errors);
            msg.Foreground = B("SError");
            Redraw();
        };

        if (post != null && post.Images.Count > 0)
        {
            foreach (var id in post.Images) att.Existing.Add((id, null));
            _ = LoadExisting();
        }
        Redraw();
        return box;

        async Task LoadExisting()
        {
            var tok = await _token();
            if (tok == null) return;
            for (int i = 0; i < att.Existing.Count; i++)
            {
                var id = att.Existing[i].Id;
                var r = await _api!.FeedbackImageAsync(tok, id);
                if (!r.Ok) { LauncherEnv.Error($"피드백 글 {post!.Id} 사진 {id} 작은 그림 실패: {r.Message}"); continue; }
                int at = att.Existing.FindIndex(x => x.Id == id);
                if (at >= 0) att.Existing[at] = (id, FbDecode(r.Value!, 240));
            }
            Redraw();
        }
    }

    /// <summary>작은 그림 칸 (120px) + 오른쪽 위 × (빼기)</summary>
    Border FbThumb(BitmapImage? thumb, Action remove)
    {
        var grid = new Grid { Width = 120, Height = 90 };
        if (thumb != null) grid.Children.Add(new Image { Source = thumb, Stretch = Stretch.UniformToFill });
        else grid.Children.Add(new TextBlock { Text = "불러오는 중", FontFamily = Font, FontSize = Fs(11), Foreground = B("SMuted"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        var x = new Button { Style = Res<Style>("SSecondary"), Content = "×", Padding = new Thickness(6, 0, 6, 0), MinWidth = 0, MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, ToolTip = "빼기" };
        x.Click += (_, _) => remove();
        grid.Children.Add(x);
        return new Border { BorderBrush = B("SLine"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 8), Child = grid, ClipToBounds = true };
    }
}
