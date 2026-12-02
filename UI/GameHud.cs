using GPR202_A3.Audio;
using GPR202_A3.Collision;
using GPR202_A3.Debugging;
using GPR202_A3.Gameplay;
using GPR202_A3.Graphics;
using GPR202_A3.Scene;
using OpenTK.Mathematics;

namespace GPR202_A3.UI
{
    /// <summary>
    /// The game's heads-up display (HUD), showing the title, balloon count, timed messages, alerts and debug readouts.
    /// The HUD is made of blocks, each with a background and text.
    /// Each block is anchored to a point of the screen, so it stays put when the window resizes.
    /// </summary>
    internal class GameHud
    {
        #region Constants
        // The font atlas, and the texture unit it binds to (the HUD draws last, so it can share the albedo unit)
        private const string FONTFILE = "UI/BitPapAtlas.png";
        private const int FONTUNIT = 0;

        // Text sizes, as whole-number multiples of the font's 16px (whole numbers keep the pixels even)
        private const int TITLESCALE = 3;
        private const int HUDSCALE = 2;
        private const int DEBUGSCALE = 1;
        private const int ALERTSCALE = 3;

        // The padding around the text inside the panel, in pixels
        private const float PANELPADDING = 3f;
        
        // Seconds a message like "Balloon collected!" stays on screen
        private const float MESSAGEDURATION = 3f;

        // Lines of the debug block
        private const int FRAMELINE = 0;
        private const int PARTICLESLINE = 1;
        private const int TERRAINLINE = 2;
        private const int VIEWLINE = 3;
        private const int CONTROLSLINE = 4;

        // For showing triangle counts in thousands
        private const float THOUSAND = 1000f;

        // Seconds between debug readout refreshes (the frame timings only change this often anyway,
        // and the particle count would otherwise change, and rebuild the HUD, every frame)
        private const float READOUTINTERVAL = 0.5f;
        #endregion
        
        #region Static Fields
        // Backgrounds: dark and see-through, with a few pixels around the text
        private static readonly Color4 PanelColor = new(0f, 0f, 0f, 0.45f);

        // Text colours
        private static readonly Color4 TitleColor = Color4.White;
        private static readonly Color4 BalloonColor = Color4.Gold;
        private static readonly Color4 MessageColor = Color4.Yellow;
        private static readonly Color4 ReadoutColor = Color4.White;
        private static readonly Color4 ControlsColor = Color4.Plum;
        private static readonly Color4 WarningColor = Color4.OrangeRed;
        private static readonly Color4 WinColor = Color4.Gold;

        // Gap between the HUD and the screen edges, in pixels
        private static readonly Vector2 ScreenMargin = new(12f, 12f);

        // Where the timed message sits: centred across the screen, 180 pixels below the middle
        private static readonly Vector2 MessageOffset = new(0f, 180f);

        // Where the alerts sit: centred across the screen, 120 pixels above the middle
        private static readonly Vector2 AlertOffset = new(0f, -120f);
        #endregion

        #region Private Fields
        // The font, the HUD and its blocks
        private readonly Font _font;
        private readonly Hud _hud;
        private readonly TextBlock _balloonText;
        private readonly TextBlock _messageText;
        private readonly TextBlock _alertText;
        private readonly TextBlock _debugText;

        // The game the HUD shows
        private readonly GameManager _gameManager;

        // What the plane last crashed into, for the crash message
        private HitSurface _crashSurface;

        // Counts down to the next debug readout refresh
        private float _readoutTimer;
        #endregion

        #region Constructors
        /// <summary>
        /// Constructor that makes the HUD's blocks and starts listening to the game.
        /// Each block is anchored to a point of the screen, so it stays put when the window resizes.
        /// </summary>
        /// <param name="title">The game's title, shown at the top.</param>
        /// <param name="screenWidth">The window's width in screen coordinates.</param>
        /// <param name="screenHeight">The window's height in screen coordinates.</param>
        /// <param name="gameManager">The game to show (and listen to).</param>
        public GameHud(string title, int screenWidth, int screenHeight, GameManager gameManager)
        {
            _gameManager = gameManager;
            _font = new Font(FONTFILE, FONTUNIT);
            _hud = new Hud(_font, screenWidth, screenHeight);

            // Game title, top centre
            TextBlock titleText = _hud.Add(new TextBlock(new RectTransform(Anchor.TopCentre, ScreenMargin), TITLESCALE,
                PanelColor, PANELPADDING));
            titleText.SetText(title, TitleColor);

            // Balloons left, bottom right
            _balloonText = _hud.Add(new TextBlock(new RectTransform(Anchor.BottomRight, ScreenMargin), HUDSCALE,
                PanelColor, PANELPADDING));

            // Timed messages, below the middle of the screen (hidden until ShowFor is called)
            _messageText = _hud.Add(new TextBlock(new RectTransform(Anchor.Centre, MessageOffset), HUDSCALE));
            _messageText.Visible = false;

            // Debug readouts, bottom left
            _debugText = _hud.Add(new TextBlock(new RectTransform(Anchor.BottomLeft, ScreenMargin), DEBUGSCALE,
                PanelColor, PANELPADDING));

            // Alerts, above the middle of the screen (hidden while there's nothing to say)
            _alertText = _hud.Add(new TextBlock(new RectTransform(Anchor.Centre, AlertOffset), ALERTSCALE,
                PanelColor, PANELPADDING));
            _alertText.Visible = false;

            _gameManager.GameStarted += OnGameStarted;
            _gameManager.BalloonCollected += OnBalloonCollected;
            _gameManager.PlaneCrashed += OnPlaneCrashed;
            _gameManager.GameWon += OnGameWon;
        }
        #endregion

        #region Public API
        /// <summary>
        /// Counts down timed messages and keeps the alert up to date. Call every update.
        /// </summary>
        public void Update(float deltaTime)
        {
            _hud.Update(deltaTime);
            UpdateAlert();
        }

        /// <summary>
        /// Refreshes the debug readouts every READOUTINTERVAL seconds (or straight after RefreshReadout).
        /// The HUD still only rebuilds when a line actually changes.
        /// </summary>
        /// <param name="deltaTime">Seconds since the last update.</param>
        /// <param name="frameTimer">The frame, CPU and GPU timings.</param>
        /// <param name="effects">The particle effects (for their counts).</param>
        /// <param name="terrain">The terrain (for its patch and triangle counts).</param>
        /// <param name="fog">The fog (for its mode).</param>
        /// <param name="audio">The audio (for whether it's muted).</param>
        /// <param name="settings">The debug toggles Game owns.</param>
        public void UpdateReadout(float deltaTime, FrameTimer frameTimer, Effects? effects, Terrain? terrain, Fog? fog,
            AudioManager? audio, (DebugView View, bool Lighting, bool Culling, bool VSync) settings)
        {
            _readoutTimer -= deltaTime;
            if (_readoutTimer > 0f)
                return;
            _readoutTimer = READOUTINTERVAL;

            _debugText.SetLine(FRAMELINE, $"Frame: {frameTimer.AverageFrameMs:0.0} ms ({frameTimer.AverageFps:0} FPS), " +
                                          $"CPU: {frameTimer.AverageRenderMs:0.00} ms, GPU: {frameTimer.AverageGpuMs:0.00} ms",
                ReadoutColor);

            int particles = 0;
            int particleDrawCalls = 0;
            if (effects != null)
            {
                particles = effects.AliveCount;
                particleDrawCalls = effects.DrawCalls;
            }
            _debugText.SetLine(PARTICLESLINE, $"Particles: {particles} ({particleDrawCalls} draw calls)", ReadoutColor);

            int patchesDrawn = 0;
            int patchCount = 0;
            float trianglesK = 0f;
            if (terrain != null)
            {
                patchesDrawn = terrain.PatchesDrawn;
                patchCount = terrain.PatchCount;
                trianglesK = terrain.TrianglesDrawn / THOUSAND;
            }
            _debugText.SetLine(TERRAINLINE, $"Terrain: {patchesDrawn}/{patchCount} patches, {trianglesK:0}k triangles",
                ReadoutColor);

            string fogMode = OnOff(false);
            if (fog != null)
                fogMode = fog.Mode.ToString();
            _debugText.SetLine(VIEWLINE, $"F1 View: {settings.View}  F2 Lighting: {OnOff(settings.Lighting)}  " +
                                         $"F3 Culling: {OnOff(settings.Culling)}  F4 VSync: {OnOff(settings.VSync)}  " +
                                         $"F5 Fog: {fogMode}",
                ControlsColor);

            bool muted = audio != null && audio.Muted;
            _debugText.SetLine(CONTROLSLINE, $"Mouse: Steer  M Mute: {OnOff(muted)}  Esc/Q: Quit", ControlsColor);
        }

        /// <summary>
        /// Refreshes the debug readouts on the next UpdateReadout (after a key changes a setting, so it shows straight away).
        /// </summary>
        public void RefreshReadout() => _readoutTimer = 0f;

        /// <summary>
        /// Keeps the blocks anchored when the window resizes.
        /// </summary>
        public void SetScreenSize(int width, int height) => _hud.SetScreenSize(width, height);

        /// <summary>
        /// Draws the HUD on top of everything. Call last in OnRenderFrame.
        /// </summary>
        public void Render() => _hud.Render();

        /// <summary>
        /// Stops listening to the game, and frees the HUD and its font.
        /// </summary>
        public void Delete()
        {
            _gameManager.GameStarted -= OnGameStarted;
            _gameManager.BalloonCollected -= OnBalloonCollected;
            _gameManager.PlaneCrashed -= OnPlaneCrashed;
            _gameManager.GameWon -= OnGameWon;

            _hud.Delete();
            _font.Delete();
        }
        #endregion

        #region Helper Methods
        /// <summary>
        /// A new game: the full balloon count, and no leftover message.
        /// </summary>
        private void OnGameStarted()
        {
            UpdateBalloonText();
            _messageText.Visible = false;
        }

        /// <summary>
        /// A balloon collected: the new count, and a message saying how many are left.
        /// </summary>
        private void OnBalloonCollected(BalloonState balloon)
        {
            UpdateBalloonText();
            _messageText.ShowFor($"Balloon collected! {_gameManager.BalloonsLeft} remaining", MessageColor, MESSAGEDURATION);
        }

        /// <summary>
        /// Remembers what the plane hit, for the crash message.
        /// </summary>
        private void OnPlaneCrashed(HitSurface surface, Vector3 point) => _crashSurface = surface;

        /// <summary>
        /// Every balloon collected: the alert says it, so the last "Balloon collected!" message goes.
        /// </summary>
        private void OnGameWon() => _messageText.Visible = false;

        /// <summary>
        /// Shows how many balloons are left. Only called when the count changes.
        /// </summary>
        private void UpdateBalloonText() =>
            _balloonText.SetText($"Balloons: {_gameManager.BalloonsLeft} / {_gameManager.BalloonsTotal}", BalloonColor);

        /// <summary>
        /// Shows the alert for what's happening: "Turn back!" outside the play area, or the crash or win message
        /// with the countdown to the next game. Called every update, but the HUD only rebuilds when the text changes
        /// (once a second, as the countdown ticks).
        /// </summary>
        private void UpdateAlert()
        {
            int secondsLeft = (int)MathF.Ceiling(_gameManager.ResetTimeLeft);

            if (_gameManager.State == GameState.Won)
            {
                _alertText.SetText($"All balloons collected!\nNew game in {secondsLeft}", WinColor);
                _alertText.Visible = true;
            }
            else if (_gameManager.State == GameState.Crashed)
            {
                _alertText.SetText($"{CrashMessage(_crashSurface)}\nNew game in {secondsLeft}", WarningColor);
                _alertText.Visible = true;
            }
            else if (_gameManager.OutOfBounds)
            {
                int boundsSecondsLeft = (int)MathF.Ceiling(_gameManager.OutOfBoundsTimeLeft);
                _alertText.SetText($"Turn back!\n{boundsSecondsLeft}", WarningColor);
                _alertText.Visible = true;
            }
            else
            {
                _alertText.Visible = false;
            }
        }

        /// <summary>
        /// The crash message for what the plane hit.
        /// </summary>
        private static string CrashMessage(HitSurface surface)
        {
            switch (surface)
            {
                case HitSurface.Water:
                    return "Crashed into the oasis!";
                case HitSurface.Prop:
                    return "Crashed into an obstacle!";
                case HitSurface.OutOfBounds:
                    return "Left the play area!";
                default:
                    return "Crashed into the sand!";
            }
        }

        /// <summary>
        /// "ON" or "OFF" for the debug readout.
        /// </summary>
        private static string OnOff(bool value) => value ? "ON" : "OFF";
        #endregion
    }
}
