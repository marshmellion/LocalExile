using System.Globalization;
using System.Text;
using LocalExile.Client.Sdk;
using LocalExile.Client.Sdk.Engine;

namespace LocalExile.AtlasExpansion.Client;

/// <summary>
/// Atlas Tree Expansion LECE NativeMods client UI:
/// <list type="bullet">
///   <item>Attaches an <b>Atlas Expansion</b> button directly onto the native Atlas Passive Tree screen (<see cref="GamePanel.AtlasPassiveTree"/>) and registers <c>Ctrl+Shift+G</c> to open/close anytime.</item>
///   <item>Renders an expandable center-hub radial passive tree window (<c>Atlas Nexus</c> at the center with outward branches registered dynamically from the server, connecting path markers, pan controls, Allocate/Refund mode toggle, Refund All confirmation, and full hover tooltips + detail inspector).</item>
///   <item>Communicates natively with the <c>atlasexpansion</c> server mod over <see cref="INetChannel"/> (<c>0x02c9</c>/<c>0x02ca</c> GatewayBus).</item>
/// </list>
/// </summary>
public sealed class AtlasExpansionClientMod : IClientMod
{
    const float BaseScaleX = 2.45f;
    const float BaseScaleY = 2.10f;
    const float HeaderH = 104f;
    const float FooterH = 214f;

    IClientContext? _ctx;
    bool _unloading;
    bool _open;
    bool _refundMode;
    bool _refundAllArmed;
    float _panX, _panY;
    float _zoom = 1.0f;
    string _selectedNodeId = "atlas_core";

    volatile bool _areaTransition;
    volatile bool _dirtyScreen = true;
    volatile bool _dirtyState;
    volatile bool _dirtyTreeLayout;
    nint _hudPanelHandle;
    nint _treeParentHandle;
    int _settle = 15;
    int _gen;
    int _hudBtnSeq;
    int _winSeq;
    bool _uiFailed;
    bool _atlasScreenVisible;
    bool _loggedAtlasDetection;
    bool _hudBtnPositioned;
    double _sinceTick;

    IUiWindow? _hudBtnWin;
    IButton? _hudBtnFace;
    IUiWindow? _treeWin;
    readonly List<IDisposable> _tooltipHandles = [];
    readonly HashSet<string> _registeredPaths = [];

    // Synced state from server over INetChannel
    readonly object _stateLock = new();
    TreeSummaryMsg _summary = new();
    readonly Dictionary<string, BranchDefMsg> _branches = new(StringComparer.OrdinalIgnoreCase);

    sealed class TreeSummaryMsg
    {
        public int Preset { get; set; }
        public string PresetName { get; set; } = "Atlas Tree 1";
        public int TotalPoints { get; set; }
        public int VanillaSpent { get; set; }
        public int ExpansionSpent { get; set; }
        public int AvailablePoints { get; set; }
        public int RespecPoints { get; set; }
        public string[] Allocated { get; set; } = [];
        public string[] BranchIds { get; set; } = [];
        public string HubName { get; set; } = "Atlas Nexus";
        public string[] HubLines { get; set; } = [];
        public string Toast { get; set; } = "";
    }

    sealed class BranchDefMsg
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string Accent { get; set; } = "D4AF37";
        public NodeDefMsg[] Nodes { get; set; } = [];
    }

    sealed class NodeDefMsg
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Kind { get; set; }
        public int Cost { get; set; } = 1;
        public float X { get; set; }
        public float Y { get; set; }
        public string[] Links { get; set; } = [];
        public string[] Lines { get; set; } = [];
        public string Accent { get; set; } = "D4AF37";
        public string RequiresMod { get; set; } = "";
    }

    sealed record NodeActionMsg(string NodeId);
    sealed record EmptyMsg();

    public void Load(IClientContext context)
    {
        _ctx = context;
        _unloading = false;
        var game = context.Game;

        // Subscribe to server state pushes on our native INetChannel ("atlasexpansion")
        context.TrackDisposable(context.Net.On<TreeSummaryMsg>(OnTreeSummary, "TreeSummary"));
        context.TrackDisposable(context.Net.On<BranchDefMsg>(OnBranchDef, "BranchDef"));

        // Register Ctrl+Shift+G shortcut to open/close Atlas Tree Expansion anytime in-game
        if (KeyChord.TryParse("Ctrl+Shift+G", out var chord))
        {
            context.TrackDisposable(game.Input.Keybinds.Register(
                "atlasexpansion.toggle",
                "Atlas Tree Expansion: Open / Close",
                chord,
                ToggleTreeWindow,
                allowWhenTextInputFocused: false,
                suppressGameInput: false));
        }

        game.Frame += OnFrame;
        game.Screens.ScreenChanged += OnScreenChanged;
        game.Lifecycle.AreaLeft += OnAreaChanged;
        game.Lifecycle.AreaEntered += OnAreaEntered;
        context.Logger.Info("Atlas Tree Expansion client UI loaded (button on Atlas Passive Tree + Ctrl+Shift+G)");
    }

    void OnScreenChanged(ScreenChangedEventArgs args)
    {
        if (_unloading) return;
        if (args.Panel is GamePanel.AtlasPassiveTree or GamePanel.Hud)
            _dirtyScreen = true;
    }

    void OnAreaChanged(string _)
    {
        _areaTransition = true;
        _dirtyScreen = true;
    }

    void OnAreaEntered(AreaEventArgs _)
    {
        _areaTransition = true;
        _dirtyScreen = true;
    }

    public void Unload()
    {
        _unloading = true;
        if (_ctx is { } ctx)
        {
            ctx.Game.Frame -= OnFrame;
            ctx.Game.Screens.ScreenChanged -= OnScreenChanged;
            ctx.Game.Lifecycle.AreaLeft -= OnAreaChanged;
            ctx.Game.Lifecycle.AreaEntered -= OnAreaEntered;
        }
        CloseTreeWindow();
        try { _hudBtnWin?.Close(); } catch { }
        _hudBtnWin = null;
        _hudBtnFace = null;
        _registeredPaths.Clear();
        _ctx = null;
    }

    void OnTreeSummary(TreeSummaryMsg msg)
    {
        lock (_stateLock)
        {
            _summary = msg;
        }
        _dirtyState = true;
        if (!string.IsNullOrWhiteSpace(msg.Toast) && _ctx is { } ctx)
        {
            try { ctx.Game.Toasts.Show("Atlas Expansion", msg.Toast, ToastSeverity.Info, TimeSpan.FromSeconds(4)); }
            catch { }
        }
    }

    void OnBranchDef(BranchDefMsg msg)
    {
        if (string.IsNullOrWhiteSpace(msg.Id)) return;
        lock (_stateLock)
        {
            _branches[msg.Id] = msg;
        }
        _dirtyTreeLayout = true;
        _dirtyState = true;
    }

    void ToggleTreeWindow()
    {
        if (_ctx is null || !_ctx.Game.Screens.IsInGame) return;
        _open = !_open;
        _refundAllArmed = false;
        _dirtyScreen = true;
        if (_open)
        {
            RequestServerState();
            _dirtyTreeLayout = true;
        }
        else
        {
            CloseTreeWindow();
        }
    }

    void RequestServerState()
    {
        try { _ctx?.Net.Send(new EmptyMsg(), "RequestState"); }
        catch { }
    }

    void OnFrame(float dt)
    {
        if (_unloading || _ctx is null) return;
        // Event-driven fast path: zero native calls when idle in-game (no UI tree scanning on hover/stash/combat).
        if (!_areaTransition && !_dirtyScreen && !_dirtyState && !_dirtyTreeLayout && !_open && _settle <= 0)
            return;
        _sinceTick += dt;
        if (_sinceTick < 0.1) return;
        _sinceTick = 0;
        try { Tick(); }
        catch (Exception ex) { _ctx.Logger.Warn("atlasexpansion UI: " + ex.Message); }
    }

    void Tick()
    {
        var ctx = _ctx!;
        if (_areaTransition)
        {
            _areaTransition = false;
            _settle = Math.Max(_settle, 15);
            // Close the modal tree popup cleanly on area change without dropping panel-attached buttons:
            // PoE reuses GamePanel.Hud / AtlasPassiveTree across area transitions, so detaching and re-attaching
            // duplicates control IDs and triggers Control::Load RuntimeError.
            if (_open)
                CloseTreeWindow();
        }

        if (!ctx.Game.Screens.IsInGame)
        {
            _settle = Math.Max(_settle, 15);
            return;
        }

        // Only reset panel-attached windows if PoE genuinely recreated GamePanel.Hud (e.g. after logging out to
        // Character Select and back in). Same NativeHandle across area transitions means our existing buttons are live.
        IUiControl? hud = null;
        try { hud = ctx.Game.Screens.GetPanelControl(GamePanel.Hud); } catch { }
        if (hud is null || hud.NativeHandle == 0 || hud.Rect.Width <= 100f || hud.Rect.Height <= 100f)
        {
            _settle = Math.Max(_settle, 15);
            return;
        }
        if (_hudPanelHandle != 0 && _hudPanelHandle != hud.NativeHandle)
        {
            ForgetUi("HUD panel recreated");
        }

        if (_settle > 0)
        {
            _settle--;
            return;
        }

        _dirtyScreen = false;
        _atlasScreenVisible = IsAtlasScreenOpen(ctx);
        UpdateAtlasToggleButton(ctx, hud, _atlasScreenVisible && !_open);

        if (_open)
        {
            if (_dirtyTreeLayout || _treeWin is not { IsOpen: true })
            {
                _dirtyTreeLayout = false;
                _dirtyState = false;
                RebuildTreeWindow(ctx);
            }
            else if (_dirtyState)
            {
                _dirtyState = false;
                // Rebuilding ensures edge/node border colours & labels reflect the exact new state cleanly.
                RebuildTreeWindow(ctx);
            }
        }
    }

    void ForgetUi(string why)
    {
        _gen++;
        _settle = 15;
        _hudBtnWin = null;
        _hudBtnFace = null;
        _hudBtnPositioned = false;
        _hudPanelHandle = 0;
        _treeParentHandle = 0;
        _uiFailed = false;
        _atlasScreenVisible = false;
        _loggedAtlasDetection = false;
        _dirtyScreen = true;
        ClearTooltips();
        _treeWin = null;
        _open = false;
        _ctx?.Logger.Info($"atlasexpansion UI reset ({why})");
    }

    void ClearTooltips()
    {
        foreach (var h in _tooltipHandles)
            try { h.Dispose(); } catch { }
        _tooltipHandles.Clear();
    }

    void CloseTreeWindow()
    {
        ClearTooltips();
        if (_treeWin is { IsOpen: true } w)
        {
            bool stillOwned = false;
            try
            {
                var hud = _ctx?.Game.Screens.GetPanelControl(GamePanel.Hud);
                stillOwned = hud is not null && hud.NativeHandle != 0 && hud.NativeHandle == _treeParentHandle;
            }
            catch { }
            if (stillOwned)
                try { w.Close(); } catch { }
        }
        _treeWin = null;
        _treeParentHandle = 0;
        _open = false;
        _refundAllArmed = false;
    }

    // ---- Atlas Passive Tree Context Detection (O(1), event-driven, no UI tree scanning) ----

    bool IsAtlasScreenOpen(IClientContext ctx)
    {
        try
        {
            if (ctx.Game.Screens.IsPanelOpen(GamePanel.AtlasPassiveTree))
            {
                LogAtlasDetected(ctx, "Screens.IsPanelOpen(AtlasPassiveTree)");
                return true;
            }
            if (ctx.Game.Screens.GetPanelControl(GamePanel.AtlasPassiveTree) is { NativeHandle: not 0, Visible: true })
            {
                LogAtlasDetected(ctx, "GetPanelControl(AtlasPassiveTree).Visible");
                return true;
            }
        }
        catch { }
        return false;
    }

    void LogAtlasDetected(IClientContext ctx, string via)
    {
        if (_loggedAtlasDetection) return;
        _loggedAtlasDetection = true;
        ctx.Logger.Info($"atlasexpansion: Atlas UI detected ({via})");
    }

    void UpdateAtlasToggleButton(IClientContext ctx, IUiControl hud, bool shouldShow)
    {
        if (_uiFailed) return;

        if (_hudBtnWin is { IsOpen: true } && _hudPanelHandle != hud.NativeHandle)
        {
            _hudBtnWin = null;
            _hudBtnFace = null;
            _hudBtnPositioned = false;
            _hudPanelHandle = 0;
        }

        if (!shouldShow)
        {
            if (_hudBtnWin is { IsOpen: true } hidden && hidden.Visible)
                try { hidden.Visible = false; } catch { }
            return;
        }

        const float bw = 220f, bh = 42f;
        if (_hudBtnWin is not { IsOpen: true })
        {
            try
            {
                int seq = ++_hudBtnSeq;
                string path = $"Metadata/UI/Mods/AtlasExpansion/HudBtn_p{seq}.ui";
                string ui = string.Create(CultureInfo.InvariantCulture, $"""
                    // Atlas Tree Expansion toggle button (shown only on Atlas & Atlas Passive Tree screens)
                    <DEFINITIONS>

                    begin Frame
                    	id = ae_hud_frame_p{seq};
                    	size = {bw}, {bh};
                    	location = 0, 0;
                    	visible = false;
                    	mouse_enabled = true;
                    	propagate_properties = false;
                    	background_colour = argb( 242, 26, 18, 12 );
                    	pixel_border_colour = rgb( 212, 175, 55 );

                    	begin Button
                    		id = btn;
                    		location = 0, 0;
                    		size = {bw}, {bh};
                    		text = "Atlas Expansion";
                    	end
                    end

                    """);
                if (_registeredPaths.Add(path))
                    ctx.TrackDisposable(ctx.Game.Files.RegisterVirtualTextFile(path, ui, priority: 50));

                var win = ctx.Game.Ui.CreateWindowInto(hud, path, $"ae_hud_p{seq}");
                var btn = win.Find<IButton>("btn");
                if (win.NativeHandle == 0 || btn is null)
                {
                    try { win.Close(); } catch { }
                    _uiFailed = true;
                    ctx.Logger.Warn("atlasexpansion: failed to attach Atlas toggle button (stopping UI creation until HUD rebuild)");
                    return;
                }
                btn.Clicked += ToggleTreeWindow;
                _hudBtnWin = win;
                _hudBtnFace = btn;
                _hudPanelHandle = hud.NativeHandle;
                RequestServerState();
            }
            catch (Exception ex)
            {
                _uiFailed = true;
                ctx.Logger.Warn("atlasexpansion: failed to attach Atlas toggle button: " + ex.Message);
                return;
            }
        }

        if (_hudBtnWin is { IsOpen: true } hw)
        {
            if (!_hudBtnPositioned)
            {
                // Place cleanly at top-right directly beneath SHOW STATS on Atlas Passive Tree.
                // GamePanel.Hud centres children against the full 1600-high 16:9 screen width (2844.44).
                const float screenW = 1600f * (16f / 9f);
                const float screenH = 1600f;
                float cx = 2360f - (screenW - bw) / 2f;
                float cy = 112f - (screenH - bh) / 2f;
                hw.SetPosition(cx, cy);
                _hudBtnPositioned = true;
            }
            if (_hudBtnFace is { } face)
            {
                int avail;
                lock (_stateLock) avail = _summary.AvailablePoints;
                string label = avail > 0 ? $"Atlas+ ({avail} pts)" : "Atlas Expansion";
                if (face.Text != label) face.Text = label;
            }
            if (!hw.Visible) hw.Visible = true;
        }
    }

    // ---- Center-Hub Radial Tree Window ----

    static string Clean(string s) => (s ?? "").Replace('"', '\'').Replace('\r', ' ').Replace('\n', ' ');

    static (int R, int G, int B) ParseHex(string? hex, int dr, int dg, int db)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length < 6) return (dr, dg, db);
        string h = hex.TrimStart('#');
        if (h.Length < 6) return (dr, dg, db);
        if (int.TryParse(h[..2], NumberStyles.HexNumber, null, out int r)
            && int.TryParse(h[2..4], NumberStyles.HexNumber, null, out int g)
            && int.TryParse(h[4..6], NumberStyles.HexNumber, null, out int b))
            return (r, g, b);
        return (dr, dg, db);
    }

    void RebuildTreeWindow(IClientContext ctx)
    {
        ClearTooltips();
        if (_treeWin is { IsOpen: true } oldWin)
            try { oldWin.Close(); } catch { }
        _treeWin = null;

        IUiControl? hud = null;
        try { hud = ctx.Game.Screens.GetPanelControl(GamePanel.Hud); } catch { }
        if (hud is null || hud.NativeHandle == 0 || hud.Rect.Width <= 100f || hud.Rect.Height <= 100f)
            return;

        // Fill almost the entire screen while staying cleanly above the bottom HUD globes / flask bar (y ~ 1393).
        float hudW = hud.Rect.Width;
        float hudH = hud.Rect.Height;
        float winW = MathF.Round(Math.Clamp(hudW - 80f, 1800f, 2480f));
        float winH = MathF.Round(Math.Clamp(hudH - 246f, 1100f, 1348f));
        const float pad = 16f;
        float canvasX = pad;
        float canvasY = pad + HeaderH + 10f;
        float canvasW = winW - pad * 2f;
        float canvasH = winH - canvasY - FooterH - pad - 10f;

        TreeSummaryMsg summary;
        List<BranchDefMsg> branches;
        lock (_stateLock)
        {
            summary = _summary;
            branches = [.. _branches.Values];
        }

        var allocated = new HashSet<string>(summary.Allocated, StringComparer.OrdinalIgnoreCase) { "atlas_core" };
        var allNodes = new Dictionary<string, (NodeDefMsg Node, string BranchName)>(StringComparer.OrdinalIgnoreCase);

        var hub = new NodeDefMsg
        {
            Id = "atlas_core",
            Name = string.IsNullOrWhiteSpace(summary.HubName) ? "Atlas Nexus" : summary.HubName,
            Kind = 0,
            Cost = 0,
            X = 0f,
            Y = 0f,
            Links = [],
            Lines = summary.HubLines.Length > 0 ? summary.HubLines : ["The center of the Expanded Atlas.", "Branches radiate outward from here."],
            Accent = "D4AF37",
        };
        allNodes[hub.Id] = (hub, "Core");
        foreach (var b in branches)
            foreach (var n in b.Nodes)
                allNodes[n.Id] = (n, b.Name);

        // Build adjacency map for reachability checks
        var adj = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in allNodes.Keys) adj[id] = new(StringComparer.OrdinalIgnoreCase);
        var edges = new List<(string A, string B)>();
        var edgeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (node, _) in allNodes.Values)
        {
            foreach (string target in node.Links)
            {
                if (!allNodes.ContainsKey(target)) continue;
                adj[node.Id].Add(target);
                adj[target].Add(node.Id);
                string key = string.Compare(node.Id, target, StringComparison.OrdinalIgnoreCase) < 0
                    ? $"{node.Id}|{target}" : $"{target}|{node.Id}";
                if (edgeKeys.Add(key)) edges.Add((node.Id, target));
            }
        }

        bool IsReachable(string id) =>
            adj.TryGetValue(id, out var nbrs) && nbrs.Any(n => allocated.Contains(n));

        // Scale world coordinates generously so every node & nameplate has spacious breathing room,
        // and auto-center the graph's bounding box inside the canvas.
        float scaleX = BaseScaleX * _zoom;
        float scaleY = BaseScaleY * _zoom;
        float minX = 0f, maxX = 0f, minY = 0f, maxY = 0f;
        foreach (var (node, _) in allNodes.Values)
        {
            if (node.X < minX) minX = node.X;
            if (node.X > maxX) maxX = node.X;
            if (node.Y < minY) minY = node.Y;
            if (node.Y > maxY) maxY = node.Y;
        }
        float midX = (minX + maxX) * 0.5f * scaleX;
        float midY = (minY + maxY) * 0.5f * scaleY;
        float originX = canvasW * 0.50f - midX + _panX;
        float originY = canvasH * 0.47f - midY + _panY;

        // Build the native .ui file dynamically for all registered branches & edges
        int seq = ++_winSeq;
        var sb = new StringBuilder(24576);
        sb.AppendLine("// Atlas Tree Expansion Full-Screen Radial Window");
        sb.AppendLine("<DEFINITIONS>");
        sb.AppendLine();
        sb.AppendLine("begin Frame");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\tid = ae_root_w{seq};");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\tsize = {winW:0}, {winH:0};");
        sb.AppendLine("\tlocation = 0, 0;");
        sb.AppendLine("\tvisible = true;");
        sb.AppendLine("\tmouse_enabled = true;");
        sb.AppendLine("\tpropagate_properties = false;");
        sb.AppendLine("\tbackground_colour = argb( 248, 10, 9, 13 );");
        sb.AppendLine("\tborder = normal,");
        sb.AppendLine("\t\t\"Art/2DArt/UIImages/Common/OrnateTopLeft\", \"Art/2DArt/UIImages/Common/OrnateTop\", \"Art/2DArt/UIImages/Common/OrnateTopRight\",");
        sb.AppendLine("\t\t\"Art/2DArt/UIImages/Common/OrnateLeft\", \"Art/2DArt/UIImages/Common/OrnateRight\",");
        sb.AppendLine("\t\t\"Art/2DArt/UIImages/Common/OrnateBottomLeft\", \"Art/2DArt/UIImages/Common/OrnateBottom\", \"Art/2DArt/UIImages/Common/OrnateBottomRight\";");
        sb.AppendLine("\tborder_position = outside;");
        sb.AppendLine();

        // Header bar (spacious two-row left block + wide right-aligned action buttons, zero overlap)
        float headerW = winW - pad * 2f;
        sb.AppendLine("\tbegin Frame");
        sb.AppendLine("\t\tid = ae_header;");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\t\tlocation = {pad:0}, {pad:0};");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\t\tsize = {headerW:0}, {HeaderH:0};");
        sb.AppendLine("\t\tbackground_colour = argb( 240, 20, 16, 14 );");
        sb.AppendLine("\t\tpixel_border_colour = rgb( 138, 104, 58 );");
        sb.AppendLine();
        sb.AppendLine("\t\tbegin Label");
        sb.AppendLine("\t\t\tid = ae_title;");
        sb.AppendLine("\t\t\tlocation = 24, 10;");
        sb.AppendLine("\t\t\tsize = 900, 42;");
        sb.AppendLine("\t\t\tauto_size = false;");
        sb.AppendLine("\t\t\ttext_align = MiddleLeft;");
        sb.AppendLine("\t\t\tfont = Fonts.LargeSC;");
        sb.AppendLine("\t\t\tforeground_colour = rgb( 238, 202, 130 );");
        sb.AppendLine("\t\t\toutline_colour = rgb( 0, 0, 0 );");
        sb.AppendLine("\t\t\ttext = \"ATLAS TREE EXPANSION\";");
        sb.AppendLine("\t\tend");
        sb.AppendLine();
        string statusText = Clean($"{summary.PresetName}   |   Available Atlas Points: {summary.AvailablePoints}   |   Expansion Spent: {summary.ExpansionSpent}   |   Orbs of Unmaking: {summary.RespecPoints}");
        float statsW = MathF.Max(800f, headerW - 720f);
        sb.AppendLine("\t\tbegin Label");
        sb.AppendLine("\t\t\tid = ae_stats;");
        sb.AppendLine("\t\t\tlocation = 24, 58;");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tsize = {statsW:0}, 32;");
        sb.AppendLine("\t\t\tauto_size = false;");
        sb.AppendLine("\t\t\ttext_align = MiddleLeft;");
        sb.AppendLine("\t\t\tfont = Fonts.Normal;");
        sb.AppendLine("\t\t\tforeground_colour = rgb( 218, 208, 188 );");
        sb.AppendLine("\t\t\toutline_colour = rgb( 0, 0, 0 );");
        sb.AppendLine($"\t\t\ttext = \"{statusText}\";");
        sb.AppendLine("\t\tend");
        sb.AppendLine();

        // Header action buttons: Mode toggle, Refund All, Close (wide & cleanly spaced)
        string modeLabel = _refundMode ? "Mode: REFUND (-1 Unmaking)" : "Mode: ALLOCATE";
        AppendButton(sb, "ae_btn_mode", headerW - 686f, 28f, 290f, 48f, modeLabel,
            _refundMode ? "argb( 240, 82, 24, 24 )" : "argb( 240, 22, 54, 30 )",
            _refundMode ? "rgb( 228, 92, 92 )" : "rgb( 108, 200, 118 )");
        string refundAllLabel = _refundAllArmed ? "Confirm Refund All?" : "Refund All";
        AppendButton(sb, "ae_btn_refund_all", headerW - 382f, 28f, 218f, 48f, refundAllLabel,
            _refundAllArmed ? "argb( 242, 128, 28, 28 )" : "argb( 240, 44, 22, 18 )",
            _refundAllArmed ? "rgb( 255, 115, 115 )" : "rgb( 172, 98, 72 )");
        AppendButton(sb, "ae_btn_close", headerW - 150f, 28f, 130f, 48f, "Close",
            "argb( 240, 38, 28, 22 )", "rgb( 182, 140, 80 )");
        sb.AppendLine("\tend");
        sb.AppendLine();

        // Radial Canvas frame
        sb.AppendLine("\tbegin Frame");
        sb.AppendLine("\t\tid = ae_canvas;");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\t\tlocation = {canvasX:0}, {canvasY:0};");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\t\tsize = {canvasW:0}, {canvasH:0};");
        sb.AppendLine("\t\tbackground_colour = argb( 236, 7, 7, 11 );");
        sb.AppendLine("\t\tpixel_border_colour = rgb( 108, 84, 48 );");
        sb.AppendLine();

        // Render clear connecting paths between linked nodes
        int dotIdx = 0;
        foreach (var (aId, bId) in edges)
        {
            var a = allNodes[aId].Node;
            var b = allNodes[bId].Node;
            float ax = originX + a.X * scaleX;
            float ay = originY + a.Y * scaleY;
            float bx = originX + b.X * scaleX;
            float by = originY + b.Y * scaleY;
            bool bothAlloc = allocated.Contains(aId) && allocated.Contains(bId);
            bool oneAlloc = allocated.Contains(aId) || allocated.Contains(bId);
            string dotBg = bothAlloc ? "argb( 255, 240, 192, 74 )"
                : oneAlloc ? "argb( 240, 185, 126, 62 )"
                : "argb( 210, 86, 82, 98 )";
            float dotSize = bothAlloc ? 10f : 8f;
            float halfDot = dotSize * 0.5f;
            float dist = MathF.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
            int steps = Math.Clamp((int)(dist / 16f), 2, 48);
            for (int s = 1; s < steps; s++)
            {
                float t = s / (float)steps;
                float px = ax + (bx - ax) * t - halfDot;
                float py = ay + (by - ay) * t - halfDot;
                if (px < 6f || py < 6f || px + dotSize > canvasW - 6f || py + dotSize > canvasH - 6f) continue;
                sb.AppendLine("\t\tbegin Frame");
                sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tid = ae_dot_{dotIdx++};");
                sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tlocation = {px:0}, {py:0};");
                sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tsize = {dotSize:0}, {dotSize:0};");
                sb.AppendLine("\t\t\tmouse_enabled = false;");
                sb.AppendLine($"\t\t\tbackground_colour = {dotBg};");
                sb.AppendLine("\t\tend");
            }
        }

        // Render each node as a clean passive-tree medallion + crisp centered nameplate underneath
        var renderedNodeIds = new List<string>();
        foreach (var (node, _) in allNodes.Values)
        {
            float baseSize = NodeMedallionSize(node.Kind);
            float sz = MathF.Round(baseSize * Math.Clamp(_zoom, 0.80f, 1.25f));
            float cx = originX + node.X * scaleX;
            float cy = originY + node.Y * scaleY;
            float nx = MathF.Round(cx - sz * 0.5f);
            float ny = MathF.Round(cy - sz * 0.5f);
            if (nx < 8f || ny < 8f || nx + sz > canvasW - 8f || ny + sz + 34f > canvasH - 50f) continue;

            bool isAlloc = allocated.Contains(node.Id);
            bool isReach = !isAlloc && IsReachable(node.Id);
            bool canAfford = summary.AvailablePoints >= node.Cost;
            bool isSelected = string.Equals(node.Id, _selectedNodeId, StringComparison.OrdinalIgnoreCase);
            var (ar, ag, ab) = ParseHex(node.Accent, 212, 175, 55);

            string outerBg, outerBorder, innerBg, innerBorder, labelColour;
            if (node.Kind == 0)
            {
                outerBg = "argb( 248, 66, 48, 18 )";
                outerBorder = "rgb( 245, 206, 98 )";
                innerBg = "argb( 245, 42, 30, 14 )";
                innerBorder = "rgb( 220, 175, 72 )";
                labelColour = "rgb( 246, 214, 134 )";
            }
            else if (isAlloc)
            {
                outerBg = $"argb( 248, {Math.Min(145, ar / 2 + 34)}, {Math.Min(115, ag / 2 + 22)}, {Math.Min(85, ab / 3 + 14)} )";
                outerBorder = $"rgb( {Math.Min(255, ar + 35)}, {Math.Min(255, ag + 35)}, {Math.Min(255, ab + 25)} )";
                innerBg = $"argb( 245, {Math.Min(110, ar / 3 + 28)}, {Math.Min(88, ag / 3 + 18)}, {Math.Min(65, ab / 4 + 12)} )";
                innerBorder = "rgb( 252, 224, 132 )";
                labelColour = "rgb( 252, 226, 152 )";
            }
            else if (isReach && canAfford)
            {
                outerBg = "argb( 242, 34, 28, 36 )";
                outerBorder = $"rgb( {ar}, {ag}, {ab} )";
                innerBg = "argb( 240, 22, 20, 28 )";
                innerBorder = $"rgb( {Math.Min(255, ar + 20)}, {Math.Min(255, ag + 20)}, {Math.Min(255, ab + 20)} )";
                labelColour = "rgb( 236, 226, 206 )";
            }
            else if (isReach)
            {
                outerBg = "argb( 235, 30, 22, 24 )";
                outerBorder = "rgb( 150, 108, 76 )";
                innerBg = "argb( 232, 20, 16, 18 )";
                innerBorder = "rgb( 120, 88, 64 )";
                labelColour = "rgb( 206, 184, 164 )";
            }
            else
            {
                outerBg = "argb( 228, 18, 17, 24 )";
                outerBorder = "rgb( 78, 74, 88 )";
                innerBg = "argb( 224, 13, 13, 18 )";
                innerBorder = "rgb( 56, 54, 66 )";
                labelColour = "rgb( 158, 154, 168 )";
            }

            // Crisp selection halo around the currently inspected node
            if (isSelected)
            {
                sb.AppendLine("\t\tbegin Frame");
                sb.AppendLine($"\t\t\tid = ae_selring_{node.Id};");
                sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tlocation = {nx - 6:0}, {ny - 6:0};");
                sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tsize = {sz + 12:0}, {sz + 12:0};");
                sb.AppendLine("\t\t\tmouse_enabled = false;");
                sb.AppendLine("\t\t\tbackground_colour = argb( 95, 255, 226, 140 );");
                sb.AppendLine("\t\t\tpixel_border_colour = rgb( 255, 232, 160 );");
                sb.AppendLine("\t\tend");
            }

            // Outer ornate medallion frame (bigger double-ring for Notable/Keystone/Hub)
            string badge = NodeBadge(node, isAlloc);
            if (node.Kind is 0 or 2 or 3)
            {
                sb.AppendLine("\t\tbegin Frame");
                sb.AppendLine($"\t\t\tid = ae_ring_{node.Id};");
                sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tlocation = {nx:0}, {ny:0};");
                sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tsize = {sz:0}, {sz:0};");
                sb.AppendLine("\t\t\tmouse_enabled = false;");
                sb.AppendLine($"\t\t\tbackground_colour = {outerBg};");
                sb.AppendLine($"\t\t\tpixel_border_colour = {outerBorder};");
                sb.AppendLine("\t\tend");
                AppendButton(sb, $"ae_node_{node.Id}", nx + 5f, ny + 5f, sz - 10f, sz - 10f, badge, innerBg, innerBorder, indent: "\t\t");
            }
            else
            {
                AppendButton(sb, $"ae_node_{node.Id}", nx, ny, sz, sz, badge, outerBg, outerBorder, indent: "\t\t");
            }

            // Clean centered nameplate pill directly below the medallion (never overlaps neighbors)
            string plateText = node.Cost > 1 ? Clean($"{node.Name} ({node.Cost} pts)") : Clean(node.Name);
            float plateW = MathF.Round(Math.Clamp(plateText.Length * 10.6f + 20f, 108f, 286f));
            const float plateH = 26f;
            float plateX = MathF.Round(Math.Clamp(cx - plateW * 0.5f, 8f, canvasW - plateW - 8f));
            float plateY = MathF.Round(ny + sz + 6f);
            string plateBorder = isSelected ? "rgb( 245, 212, 128 )"
                : isAlloc ? outerBorder
                : isReach ? "rgb( 116, 92, 62 )"
                : "rgb( 56, 54, 66 )";
            sb.AppendLine("\t\tbegin Frame");
            sb.AppendLine($"\t\t\tid = ae_lblbg_{node.Id};");
            sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tlocation = {plateX:0}, {plateY:0};");
            sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tsize = {plateW:0}, {plateH:0};");
            sb.AppendLine("\t\t\tmouse_enabled = false;");
            sb.AppendLine("\t\t\tbackground_colour = argb( 218, 12, 11, 16 );");
            sb.AppendLine($"\t\t\tpixel_border_colour = {plateBorder};");
            sb.AppendLine("\t\t\tbegin Label");
            sb.AppendLine($"\t\t\t\tid = ae_lbl_{node.Id};");
            sb.AppendLine("\t\t\t\tlocation = 10, 2;");
            sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\t\tsize = {plateW - 14:0}, {plateH - 4:0};");
            sb.AppendLine("\t\t\t\tauto_size = false;");
            sb.AppendLine("\t\t\t\ttext_align = MiddleLeft;");
            sb.AppendLine("\t\t\t\tfont = Fonts.Normal;");
            sb.AppendLine($"\t\t\t\tforeground_colour = {labelColour};");
            sb.AppendLine("\t\t\t\toutline_colour = rgb( 0, 0, 0 );");
            sb.AppendLine($"\t\t\t\ttext = \"{plateText}\";");
            sb.AppendLine("\t\t\tend");
            sb.AppendLine("\t\tend");

            renderedNodeIds.Add(node.Id);
        }

        // Subtle hint text in bottom-left of canvas
        sb.AppendLine("\t\tbegin Label");
        sb.AppendLine("\t\t\tid = ae_hint;");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tlocation = 18, {canvasH - 36:0};");
        sb.AppendLine("\t\t\tsize = 980, 26;");
        sb.AppendLine("\t\t\tauto_size = false;");
        sb.AppendLine("\t\t\ttext_align = MiddleLeft;");
        sb.AppendLine("\t\t\tfont = Fonts.Normal;");
        sb.AppendLine("\t\t\tforeground_colour = rgb( 150, 144, 136 );");
        sb.AppendLine("\t\t\toutline_colour = rgb( 0, 0, 0 );");
        sb.AppendLine("\t\t\ttext = \"Click any node to Allocate / Inspect  |  Hover for full tooltip  |  Ctrl+Shift+G to toggle\";");
        sb.AppendLine("\t\tend");

        // Zoom + Pan toolbar cleanly aligned in bottom-right of the canvas
        float tbY = canvasH - 46f;
        string zoomPct = $"{MathF.Round(_zoom * 100f):0}%";
        AppendButton(sb, "ae_zoom_out", canvasW - 498f, tbY, 40f, 36f, "-", "argb( 230, 24, 20, 18 )", "rgb( 132, 102, 62 )", indent: "\t\t");
        AppendButton(sb, "ae_zoom_reset", canvasW - 452f, tbY, 74f, 36f, zoomPct, "argb( 230, 24, 20, 18 )", "rgb( 132, 102, 62 )", indent: "\t\t");
        AppendButton(sb, "ae_zoom_in", canvasW - 372f, tbY, 40f, 36f, "+", "argb( 230, 24, 20, 18 )", "rgb( 132, 102, 62 )", indent: "\t\t");
        AppendButton(sb, "ae_pan_center", canvasW - 314f, tbY, 96f, 36f, "Center", "argb( 230, 24, 20, 18 )", "rgb( 132, 102, 62 )", indent: "\t\t");
        AppendButton(sb, "ae_pan_left", canvasW - 206f, tbY, 44f, 36f, "<", "argb( 230, 24, 20, 18 )", "rgb( 132, 102, 62 )", indent: "\t\t");
        AppendButton(sb, "ae_pan_up", canvasW - 156f, tbY, 44f, 36f, "^", "argb( 230, 24, 20, 18 )", "rgb( 132, 102, 62 )", indent: "\t\t");
        AppendButton(sb, "ae_pan_down", canvasW - 106f, tbY, 44f, 36f, "v", "argb( 230, 24, 20, 18 )", "rgb( 132, 102, 62 )", indent: "\t\t");
        AppendButton(sb, "ae_pan_right", canvasW - 56f, tbY, 44f, 36f, ">", "argb( 230, 24, 20, 18 )", "rgb( 132, 102, 62 )", indent: "\t\t");

        sb.AppendLine("\tend");
        sb.AppendLine();

        // Bottom Inspector Panel showing full details of the selected node (fits up to 6 lines cleanly)
        var selTuple = allNodes.TryGetValue(_selectedNodeId, out var found) ? found : allNodes["atlas_core"];
        var sel = selTuple.Node;
        bool selAlloc = allocated.Contains(sel.Id);
        bool selReach = !selAlloc && IsReachable(sel.Id);
        string selKindName = sel.Kind switch { 0 => "Hub", 2 => "Notable", 3 => "Keystone", _ => "Passive" };
        string selStatus = sel.Kind == 0 ? "Origin"
            : selAlloc ? (_refundMode ? "Allocated - Click to REFUND (-1 Orb of Unmaking)" : "Allocated")
            : selReach ? (summary.AvailablePoints >= sel.Cost ? $"Available - Click to ALLOCATE (-{sel.Cost} pt{(sel.Cost == 1 ? "" : "s")})" : $"Need {sel.Cost} Atlas Passive Points (have {summary.AvailablePoints})")
            : "Locked - Allocate a connected node first";

        sb.AppendLine("\tbegin Frame");
        sb.AppendLine("\t\tid = ae_footer;");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\t\tlocation = {canvasX:0}, {canvasY + canvasH + 10:0};");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\t\tsize = {canvasW:0}, {FooterH:0};");
        sb.AppendLine("\t\tbackground_colour = argb( 242, 18, 15, 16 );");
        sb.AppendLine("\t\tpixel_border_colour = rgb( 138, 104, 58 );");
        sb.AppendLine();
        sb.AppendLine("\t\tbegin Label");
        sb.AppendLine("\t\t\tid = ae_sel_header;");
        sb.AppendLine("\t\t\tlocation = 24, 12;");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tsize = {canvasW - 48:0}, 30;");
        sb.AppendLine("\t\t\tauto_size = false;");
        sb.AppendLine("\t\t\ttext_align = MiddleLeft;");
        sb.AppendLine("\t\t\tfont = Fonts.NormalSC;");
        sb.AppendLine("\t\t\tforeground_colour = rgb( 238, 202, 130 );");
        sb.AppendLine("\t\t\toutline_colour = rgb( 0, 0, 0 );");
        sb.AppendLine($"\t\t\ttext = \"{Clean($"{sel.Name}   [{selTuple.BranchName} {selKindName}]   -   {selStatus}")}\";");
        sb.AppendLine("\t\tend");
        sb.AppendLine();
        sb.AppendLine("\t\tbegin Frame");
        sb.AppendLine("\t\t\tid = ae_sel_divider;");
        sb.AppendLine("\t\t\tlocation = 24, 46;");
        sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tsize = {canvasW - 48:0}, 2;");
        sb.AppendLine("\t\t\tmouse_enabled = false;");
        sb.AppendLine("\t\t\tbackground_colour = argb( 160, 148, 114, 64 );");
        sb.AppendLine("\t\tend");

        for (int i = 0; i < Math.Min(6, sel.Lines.Length); i++)
        {
            sb.AppendLine("\t\tbegin Label");
            sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tid = ae_sel_line_{i};");
            sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tlocation = 28, {56 + i * 25};");
            sb.AppendLine(CultureInfo.InvariantCulture, $"\t\t\tsize = {canvasW - 56:0}, 23;");
            sb.AppendLine("\t\t\tauto_size = false;");
            sb.AppendLine("\t\t\ttext_align = MiddleLeft;");
            sb.AppendLine("\t\t\tfont = Fonts.Normal;");
            sb.AppendLine("\t\t\tforeground_colour = rgb( 182, 212, 255 );");
            sb.AppendLine("\t\t\toutline_colour = rgb( 0, 0, 0 );");
            sb.AppendLine($"\t\t\ttext = \"{Clean(sel.Lines[i])}\";");
            sb.AppendLine("\t\tend");
        }
        sb.AppendLine("\tend");
        sb.AppendLine("end");

        string path = $"Metadata/UI/Mods/AtlasExpansion/Tree_g{_gen}_w{seq}.ui";
        if (_registeredPaths.Add(path))
            ctx.TrackDisposable(ctx.Game.Files.RegisterVirtualTextFile(path, sb.ToString(), priority: 50));

        var win = ctx.Game.Ui.CreateWindowInto(hud, path, $"ae_tree_g{_gen}_w{seq}");
        if (win.NativeHandle == 0)
        {
            try { win.Close(); } catch { }
            ctx.Logger.Warn("atlasexpansion: failed to create tree window in GamePanel.Hud");
            return;
        }
        // Align top cleanly at y = 26 so the bottom edge sits right above the HUD bar / globes (y ~ 1374).
        float winCy = 26f - (hudH - winH) / 2f;
        win.SetPosition(0f, winCy);
        win.Visible = true;
        _treeWin = win;
        _treeParentHandle = hud.NativeHandle;

        // Wire header, zoom, & pan buttons
        if (win.Find<IButton>("ae_btn_close_btn") is { } closeBtn)
            closeBtn.Clicked += CloseTreeWindow;
        if (win.Find<IButton>("ae_btn_mode_btn") is { } modeBtn)
            modeBtn.Clicked += () => { _refundMode = !_refundMode; _refundAllArmed = false; _dirtyTreeLayout = true; };
        if (win.Find<IButton>("ae_btn_refund_all_btn") is { } refAllBtn)
            refAllBtn.Clicked += () =>
            {
                if (!_refundAllArmed) { _refundAllArmed = true; _dirtyTreeLayout = true; }
                else { _refundAllArmed = false; SendAction("RefundAll", new EmptyMsg()); }
            };
        if (win.Find<IButton>("ae_zoom_out_btn") is { } zo) zo.Clicked += () => { _zoom = Math.Clamp(_zoom - 0.15f, 0.65f, 1.60f); _dirtyTreeLayout = true; };
        if (win.Find<IButton>("ae_zoom_in_btn") is { } zi) zi.Clicked += () => { _zoom = Math.Clamp(_zoom + 0.15f, 0.65f, 1.60f); _dirtyTreeLayout = true; };
        if (win.Find<IButton>("ae_zoom_reset_btn") is { } zr) zr.Clicked += () => { _zoom = 1.0f; _dirtyTreeLayout = true; };
        if (win.Find<IButton>("ae_pan_left_btn") is { } pl) pl.Clicked += () => { _panX += 180f; _dirtyTreeLayout = true; };
        if (win.Find<IButton>("ae_pan_right_btn") is { } pr) pr.Clicked += () => { _panX -= 180f; _dirtyTreeLayout = true; };
        if (win.Find<IButton>("ae_pan_up_btn") is { } pu) pu.Clicked += () => { _panY += 140f; _dirtyTreeLayout = true; };
        if (win.Find<IButton>("ae_pan_down_btn") is { } pd) pd.Clicked += () => { _panY -= 140f; _dirtyTreeLayout = true; };
        if (win.Find<IButton>("ae_pan_center_btn") is { } pc) pc.Clicked += () => { _panX = 0f; _panY = 0f; _zoom = 1.0f; _dirtyTreeLayout = true; };

        // Wire every node button (click = allocate/refund + select; hover = native TooltipContent!)
        foreach (string nodeId in renderedNodeIds)
        {
            if (win.Find<IButton>($"ae_node_{nodeId}_btn") is not { } nbtn) continue;
            string capturedId = nodeId;
            var captured = allNodes[capturedId];
            nbtn.Clicked += () => OnNodeClicked(capturedId, allocated.Contains(capturedId));
            try
            {
                var tt = ctx.Game.Tooltips.AttachTooltip(nbtn, () => BuildNodeTooltip(captured.Node, captured.BranchName, allocated, summary, IsReachable(capturedId)));
                _tooltipHandles.Add(tt);
            }
            catch { }
        }
    }

    void OnNodeClicked(string nodeId, bool isAllocated)
    {
        _selectedNodeId = nodeId;
        _refundAllArmed = false;
        if (nodeId.Equals("atlas_core", StringComparison.OrdinalIgnoreCase))
        {
            _dirtyTreeLayout = true;
            return;
        }
        if (_refundMode)
        {
            if (isAllocated) SendAction("RefundNode", new NodeActionMsg(nodeId));
            else _dirtyTreeLayout = true;
        }
        else
        {
            if (!isAllocated) SendAction("AllocateNode", new NodeActionMsg(nodeId));
            else _dirtyTreeLayout = true;
        }
    }

    void SendAction<T>(string messageType, T payload)
    {
        try { _ctx?.Net.Send(payload, messageType); }
        catch (Exception ex) { _ctx?.Logger.Warn($"atlasexpansion send {messageType} failed: {ex.Message}"); }
    }

    TooltipContent BuildNodeTooltip(NodeDefMsg node, string branchName, HashSet<string> allocated, TreeSummaryMsg summary, bool reachable)
    {
        bool isAlloc = allocated.Contains(node.Id);
        string kindName = node.Kind switch { 0 => "Atlas Hub", 2 => "Notable", 3 => "Keystone", _ => "Small Passive" };
        var lines = new List<TooltipLine>
        {
            new($"{branchName} — {kindName}  |  Cost: {node.Cost} Atlas Passive Point{(node.Cost == 1 ? "" : "s")}", "#D8B878"),
        };
        foreach (string line in node.Lines)
            lines.Add(new TooltipLine(line, "#AACCFF"));

        if (node.Kind == 0)
            lines.Add(new TooltipLine("Always allocated (center hub).", "#D4AF37"));
        else if (isAlloc)
            lines.Add(new TooltipLine(_refundMode ? "Click to Refund (-1 Orb of Unmaking)" : "Allocated (switch to Refund mode to unallocate)", "#80E080"));
        else if (reachable && summary.AvailablePoints >= node.Cost)
            lines.Add(new TooltipLine($"Click to Allocate (-{node.Cost} Atlas Passive Point{(node.Cost == 1 ? "" : "s")})", "#FFD86B"));
        else if (reachable)
            lines.Add(new TooltipLine($"Need {node.Cost} Atlas Passive Points (have {summary.AvailablePoints})", "#FF7070"));
        else
            lines.Add(new TooltipLine("Locked — allocate a connected passive first.", "#A0A0A8"));

        ItemRarity rarity = node.Kind switch
        {
            3 => ItemRarity.Unique,
            2 => ItemRarity.Rare,
            0 => ItemRarity.Unique,
            _ => ItemRarity.Magic,
        };
        return TooltipContent.FromLines(node.Name, lines, rarity);
    }

    static float NodeMedallionSize(int kind) => kind switch
    {
        0 => 84f, // Core Hub
        2 => 68f, // Notable
        3 => 86f, // Capstone Keystone
        _ => 52f, // Small Passive
    };

    static string NodeBadge(NodeDefMsg node, bool isAlloc)
    {
        if (node.Kind == 0) return "HUB";
        if (node.Kind == 3) return isAlloc ? "KEY*" : $"{node.Cost} PT";
        if (node.Kind == 2) return isAlloc ? "[*]" : (node.Cost > 1 ? $"{node.Cost} PT" : "+");
        if (isAlloc) return "*";
        string n = node.Name ?? "";
        if (n.EndsWith(" III", StringComparison.Ordinal)) return "III";
        if (n.EndsWith(" II", StringComparison.Ordinal)) return "II";
        if (n.EndsWith(" I", StringComparison.Ordinal)) return "I";
        return node.Cost > 1 ? $"{node.Cost}" : "+";
    }

    static void AppendButton(StringBuilder sb, string id, float x, float y, float w, float h, string text, string bg, string border, string indent = "\t\t")
    {
        sb.AppendLine($"{indent}begin Frame");
        sb.AppendLine($"{indent}\tid = {id};");
        sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}\tlocation = {x:0}, {y:0};");
        sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}\tsize = {w:0}, {h:0};");
        sb.AppendLine($"{indent}\tmouse_enabled = true;");
        sb.AppendLine($"{indent}\tpropagate_properties = false;");
        sb.AppendLine($"{indent}\tbackground_colour = {bg};");
        sb.AppendLine($"{indent}\tpixel_border_colour = {border};");
        sb.AppendLine($"{indent}\tbegin Button");
        sb.AppendLine($"{indent}\t\tid = {id}_btn;");
        sb.AppendLine($"{indent}\t\tlocation = 0, 0;");
        sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}\t\tsize = {w:0}, {h:0};");
        sb.AppendLine($"{indent}\t\ttext = \"{Clean(text)}\";");
        sb.AppendLine($"{indent}\tend");
        sb.AppendLine($"{indent}end");
    }
}
