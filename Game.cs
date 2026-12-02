using System.Diagnostics;
using GPR202_A3.Audio;
using GPR202_A3.Collision;
using GPR202_A3.Debugging;
using GPR202_A3.Gameplay;
using GPR202_A3.Graphics;
using GPR202_A3.Scene;
using GPR202_A3.UI;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace GPR202_A3
{
    /// <summary>
    /// The game window: loads the scene, runs the game in OnUpdateFrame and draws it in OnRenderFrame.
    /// Balloon Hunt: fly the plane with the mouse and collect every balloon.
    /// </summary>
    internal class Game : GameWindow
    {
        #region Constants
        // The ambient light strength, which is multiplied by the sun's color and added to every lit pixel.
        private const float AMBIENTSTRENGTH = 0.45f;

        // Size of the crater a crash into the sand leaves
        private const float CRATERRADIUS = 18f;
        private const float CRATERDEPTH = 8f;
        
        // Engine sound: pitch (playback speed) at full climb and full dive, easing back to 1 when level.
        // It's a bit louder on the climb, like it's working harder.
        private const float ENGINECLIMBPITCH = 1.25f;
        private const float ENGINEDIVEPITCH = 0.9f;
        private const float ENGINECLIMBVOLUME = 1.15f;
        private const float NORMALPITCH = 1f;
        private const float NORMALVOLUME = 1f;
        #endregion
        
        #region Static Fields
        // Sunlight for every lit shader. The direction is the way the light travels,
        // from the sunset in the skybox's front (+Z) face, about 15 degrees above the horizon.
        private static readonly Vector3 SunDirection = Vector3.Normalize(new Vector3(0f, -0.26f, -1f));
        private static readonly Vector3 SunColor = new(1f, 0.8f, 0.6f); // orange sunset light

        // Clip plane for the main pass. Clipping is off then, so it isn't used; this just gives the uniform a value.
        private static readonly Vector4 NoClipPlane = Vector4.Zero;

        // Shown where nothing is drawn (normally covered by the skybox)
        private static readonly Color4 ClearColor = new(0.3f, 0.4f, 0.5f, 1f);

        // Confetti bursts a bit above a collected balloon's centre
        private static readonly Vector3 BalloonConfettiOffset = new(0f, 10f, 0f);

        // Every debug key (pressing one refreshes the debug readout straight away)
        private static readonly Keys[] DebugKeys = [Keys.F1, Keys.F2, Keys.F3, Keys.F4, Keys.F5];
        #endregion

        #region Private Fields
        // Window size in screen coordinates (the same space as the mouse position)
        private int _width;
        private int _height;

        // Title of the game
        private readonly string _title;

        // Render pipeline
        private ShaderProgram? _modelShader;
        private ShaderProgram? _instancedShader; // same lighting as _modelShader, but one draw places many copies
        private bool _useBackfaceCulling = true;
        private bool _useLighting = true;
        private bool _useVSync = true;

        // The window's size in pixels (larger than _width/_height on a Retina display)
        private Vector2i _framebufferSize;

        // What the shaders output (texture, normals, UVs, wireframe, metallic, roughness)
        private static readonly int DebugViewCount = Enum.GetValues<DebugView>().Length;
        private DebugView _debugView;

        // Frame, CPU and GPU timing
        private readonly FrameTimer _frameTimer = new();

        // The HUD (title, balloons left, messages, alerts and debug readouts)
        private GameHud? _gameHud;

        // Scene
        private Camera? _camera;
        private Skybox? _skybox;
        private Terrain? _terrain;
        private Plane? _plane;
        private Balloon? _balloonModel;
        private Props? _props;
        private Effects? _effects;
        private AudioManager? _audio;

        private Water? _water;

        // Fog settings, shared by every world shader (F5 changes the mode)
        private Fog? _fog;

        // Game state
        private readonly GameManager _gameManager = new();
        #endregion

        #region Constructors
        /// <summary>
        /// Constructor that sets up the window.
        /// </summary>
        /// <param name="width">The window's width.</param>
        /// <param name="height">The window's height.</param>
        /// <param name="title">The window's title.</param>
        public Game(int width, int height, string title)
            : base(GameWindowSettings.Default, NativeWindowSettings.Default)
        {
            _width = width;
            _height = height;
            _title = title;

            Title = _title;
            CenterWindow(new Vector2i(_width, _height));
        }
        #endregion

        #region OpenGL Overrides
        /// <summary>
        /// Creates every GPU resource and starts the first game.
        /// </summary>
        protected override void OnLoad()
        {
            base.OnLoad();
            var loadTimer = Stopwatch.StartNew();

            // --- Debugging and HUD Setup ---
            _frameTimer.Initialize();
            _gameHud = new GameHud(_title, _width, _height, _gameManager);

            // --- Render state ---
            GL.ClearColor(ClearColor);
            GL.Enable(EnableCap.DepthTest);
            if (_useBackfaceCulling)
                GL.Enable(EnableCap.CullFace);
            // Front faces are counter-clockwise (OpenGL's default, and what Blender exports)
            GL.FrontFace(FrontFaceDirection.Ccw);
            VSync = VSyncMode.On;

            // --- Model shaders (both share Model.frag, only the vertex shader differs) ---
            _modelShader = new ShaderProgram("Model.vert", "Model.frag");
            SetupModelShader(_modelShader);
            _instancedShader = new ShaderProgram("ModelInstanced.vert", "Model.frag");
            SetupModelShader(_instancedShader);

            // --- Scene ---
            // Six faces in OpenGL's cube map order: +X, -X, +Y, -Y, +Z, -Z
            _skybox = new Skybox(["Skybox/px.png", "Skybox/nx.png", "Skybox/py.png", "Skybox/ny.png", "Skybox/pz.png", "Skybox/nz.png"]);
            _terrain = new Terrain(); // first, so things can be placed on it
            _terrain.SetLighting(SunDirection, SunColor, AMBIENTSTRENGTH);
            _framebufferSize = FramebufferSize;
            _water = new Water(_framebufferSize.X, _framebufferSize.Y);
            _water.SetLighting(SunDirection, SunColor);
            _terrain.SetArea(Vector2.Zero, Water.HalfSize); // the refraction pass only needs the oasis, at the centre
            _plane = new Plane(GameManager.GetStartPosition());
            _balloonModel = new Balloon();
            _props = new Props(); // after the terrain, since placement reads its heights
            _effects = new Effects();
            _audio = new AudioManager();
            _audio.PlayLooping(Sound.Music);
            _fog = new Fog(SunDirection, SunColor, Terrain.WaterLevel, Skybox.CUBEMAPUNIT);
            UploadFog();

            // --- Camera ---
            _camera = new Camera(_width, _height);
            UploadProjection();
            CursorState = CursorState.Grabbed; // hide the cursor and keep it in the window

            // --- Start a new game ---
            _gameManager.BalloonCollected += OnBalloonCollected;
            _gameManager.PlaneCrashed += OnPlaneCrashed;
            _gameManager.GameWon += OnGameWon;
            _gameManager.GameStarted += OnGameStarted;
            _gameManager.SetObstacles(_props.Colliders);
            _gameManager.StartNewGame(_plane);

            loadTimer.Stop();
            Log.Info($"Load time: {loadTimer.Elapsed.TotalMilliseconds:0} ms");
            Log.CheckGLError("OnLoad");
        }

        /// <summary>
        /// Frees every GPU resource.
        /// </summary>
        protected override void OnUnload()
        {
            base.OnUnload();

            _plane?.Delete();
            _balloonModel?.Delete();
            _props?.Delete();
            _effects?.Delete();
            _audio?.Delete();
            _terrain?.Delete();
            _water?.Delete();
            _skybox?.Delete();
            Material.DeleteDefaults();
            _modelShader?.Delete();
            _instancedShader?.Delete();
            _frameTimer.Delete();
            _gameHud?.Delete();
        }

        /// <summary>
        /// Keeps the camera and debug text in step with the window size.
        /// </summary>
        protected override void OnResize(ResizeEventArgs e)
        {
            base.OnResize(e);

            // Window size in screen coordinates. On a Retina display this is smaller than the framebuffer
            // (in pixels), so the viewport is set in OnFramebufferResize instead.
            _width = e.Width;
            _height = e.Height;

            _camera?.SetScreenSize(_width, _height);
            UploadProjection();
            _gameHud?.SetScreenSize(_width, _height);
        }

        /// <summary>
        /// Sets the viewport to the framebuffer's size in pixels.
        /// </summary>
        protected override void OnFramebufferResize(FramebufferResizeEventArgs e)
        {
            base.OnFramebufferResize(e);
            _framebufferSize = new Vector2i(e.Width, e.Height);
            GL.Viewport(0, 0, e.Width, e.Height);
            _water?.Resize(e.Width, e.Height);
        }

        /// <summary>
        /// Pauses the sound when the window loses focus (the game pauses then too), and resumes it when it comes back.
        /// </summary>
        protected override void OnFocusedChanged(FocusedChangedEventArgs e)
        {
            base.OnFocusedChanged(e);
            if (e.IsFocused)
                _audio?.ResumeAll();
            else
                _audio?.PauseAll();
        }

        /// <summary>
        /// Game logic: input, the plane, the balloons and the camera.
        /// </summary>
        protected override void OnUpdateFrame(FrameEventArgs args)
        {
            base.OnUpdateFrame(args);

            // Seconds since the last update, so movement doesn't depend on the frame rate
            float deltaTime = (float)args.Time;
            _gameHud?.Update(deltaTime);

            KeyboardState kb = KeyboardState;
            if (kb.IsKeyPressed(Keys.Escape) || kb.IsKeyPressed(Keys.Q))
            {
                Close();
                return;
            }

            // M: mute on/off
            if (kb.IsKeyPressed(Keys.M) && _audio != null)
            {
                _audio.Muted = !_audio.Muted;
                _gameHud?.RefreshReadout();
            }

            // A debug key refreshes the readout straight away, so the toggles respond instantly
            if (HandleDebugKeys(kb))
                _gameHud?.RefreshReadout();
            _gameHud?.UpdateReadout(deltaTime, _frameTimer, _effects, _terrain, _fog, _audio,
                (_debugView, _useLighting, _useBackfaceCulling, _useVSync));

            // Pause while the window isn't focused
            if (!IsFocused || _plane == null || _camera == null)
                return;

            // A crashed plane stays where it crashed (hidden), so the camera keeps watching the fire
            if (!_gameManager.PlaneDestroyed)
                _plane.Update(MouseState, _width, _height, deltaTime);
            _gameManager.Update(_plane, deltaTime);
            UpdateAudio();

            Plane? trailPlane = _gameManager.PlaneDestroyed ? null : _plane; // no smoke trail once it's gone
            _water?.Update(deltaTime);
            _effects?.Update(trailPlane, deltaTime);
            _camera.Follow(_plane.Position, _plane.Forward, deltaTime);
        }

        /// <summary>
        /// Draws the water's reflection and refraction (if the water is on screen), then the scene, the water,
        /// the sky, and the HUD on top.
        /// </summary>
        protected override void OnRenderFrame(FrameEventArgs args)
        {
            // Timing stops before SwapBuffers, which is where VSync waits
            _frameTimer.BeginFrame();

            if (_camera != null)
            {
                Matrix4 view = _camera.GetViewMatrix();

                // Terrain detail levels for this frame, from the real camera (every pass uses the same ones)
                _terrain?.SelectLevels(_camera.Position);

                bool drawWater = _water != null && _water.IsVisible(view, _camera.GetProjectionMatrix());

                if (drawWater && _water != null)
                    RenderWaterPasses(_water, _camera);

                // --- Main pass ---
                GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

                // Wireframe: draw only the triangle edges
                if (_debugView == DebugView.Wireframe)
                    GL.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Line);

                RenderScene(view, _camera.Position, NoClipPlane, drawModels: true);

                // After the opaque scene, so the shallow edges can fade into the sand underneath
                if (drawWater)
                    _water?.Render(view, _camera.Position, _debugView, _useLighting);

                // Back to filled polygons for the sky and HUD
                GL.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);

                // Last of the solid things, so the sky is only drawn where nothing else covers it
                _skybox?.Render(view);

                // See-through, so after everything they can be seen through (including the sky)
                _effects?.Render(view, _camera.Position);
            }

            _gameHud?.Render();

            _frameTimer.EndFrame(args.Time);
            Context.SwapBuffers();
            base.OnRenderFrame(args);
        }
        #endregion

        #region Helper Methods
        /// <summary>
        /// Draws the models (if asked) and the terrain. Used by the main pass and both water passes.
        /// </summary>
        /// <param name="view">The view matrix for this pass.</param>
        /// <param name="cameraPosition">The camera position for this pass (for highlights and reflections).</param>
        /// <param name="clipPlane">The clip plane for this pass (only used while clipping is enabled).</param>
        /// <param name="drawModels">Whether to draw the plane, balloons and props (the refraction pass skips them).</param>
        /// <param name="terrainAreaOnly">Whether to draw only the terrain under the water.</param>
        private void RenderScene(Matrix4 view, Vector3 cameraPosition, Vector4 clipPlane, bool drawModels, bool terrainAreaOnly = false)
        {
            // Each pass binds its textures again, so materials can't skip themselves based on an earlier pass
            Material.ResetLastApplied();

            if (drawModels && _modelShader != null)
            {
                SetPassUniforms(_modelShader, view, cameraPosition, clipPlane);
                if (!_gameManager.PlaneDestroyed)
                    _plane?.Render(_modelShader);
                if (_balloonModel != null)
                {
                    foreach (var balloon in _gameManager.Balloons)
                        _balloonModel.Render(_modelShader, balloon);
                }
            }

            if (drawModels && _instancedShader != null && _props != null)
            {
                SetPassUniforms(_instancedShader, view, cameraPosition, clipPlane);
                _props.Render(_instancedShader);
            }

            // After the models, so terrain pixels hidden behind them are skipped by the depth test
            _terrain?.Render(view, cameraPosition, clipPlane, _debugView, _useLighting, terrainAreaOnly);
        }

        /// <summary>
        /// Uploads the model shader values that never change (lighting and texture units).
        /// </summary>
        private static void SetupModelShader(ShaderProgram shader)
        {
            shader.Bind();
            shader.SetVector3("lightDir", SunDirection);
            shader.SetVector3("lightColor", SunColor);
            shader.SetFloat("ambientStrength", AMBIENTSTRENGTH);
            shader.SetInt("AlbedoMap", Material.ALBEDOMAPUNIT);
            shader.SetInt("NormalMap", Material.NORMALMAPUNIT);
            shader.SetInt("MetallicMap", Material.METALLICMAPUNIT);
            shader.SetInt("RoughnessMap", Material.ROUGHNESSMAPUNIT);
            shader.SetInt("SkyboxMap", Skybox.CUBEMAPUNIT);
        }

        /// <summary>
        /// Binds a model shader and uploads the values that change each pass.
        /// </summary>
        private void SetPassUniforms(ShaderProgram shader, Matrix4 view, Vector3 cameraPosition, Vector4 clipPlane)
        {
            shader.Bind();
            shader.SetMatrix4("view", view);
            shader.SetVector3("cameraPos", cameraPosition);
            shader.SetVector4("clipPlane", clipPlane);
            shader.SetInt("DebugView", (int)_debugView);
            shader.SetInt("UseLighting", _useLighting ? 1 : 0);
        }

        /// <summary>
        /// Draws the scene into the water's two framebuffers:
        /// the reflection (from a camera mirrored below the water, keeping only what's above it)
        /// and the refraction (from the normal camera, keeping only what's below the water).
        /// </summary>
        private void RenderWaterPasses(Water water, Camera camera)
        {
            // Clip distance 0 is what the shaders' clipPlane feeds; it's only on for these two passes
            GL.Enable(EnableCap.ClipDistance0);

            // Reflection: models, terrain above the water, and the sky
            water.BeginReflection();
            Matrix4 reflectionView = camera.GetReflectionViewMatrix(Terrain.WaterLevel);
            RenderScene(reflectionView, camera.GetReflectionPosition(Terrain.WaterLevel), water.ReflectionClipPlane, drawModels: true);
            _skybox?.Render(reflectionView);

            // Refraction: only the terrain under the water (the plane and balloons are never under it)
            water.BeginRefraction();
            RenderScene(camera.GetViewMatrix(), camera.Position, water.RefractionClipPlane, drawModels: false, terrainAreaOnly: true);

            GL.Disable(EnableCap.ClipDistance0);

            // Back to drawing into the window
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            GL.Viewport(0, 0, _framebufferSize.X, _framebufferSize.Y);
        }

        /// <summary>
        /// A new game (the GameManager has already reset the balloons and the plane, and the HUD updates itself):
        /// clear the effects, snap the camera back, and restart the sound.
        /// </summary>
        private void OnGameStarted()
        {
            if (_plane == null)
                return;

            _effects?.Clear(_plane);
            _camera?.SnapTo(_plane.Position, _plane.Forward);

            // Music back on (if a sting paused it), and the engine running
            _audio?.Resume(Sound.Music);
            _audio?.Stop(Sound.WarningBeep);
            _audio?.PlayLooping(Sound.Engine);
        }

        /// <summary>
        /// The plane crashed: a crater if it hit the sand, then the fire, smoke and sound.
        /// </summary>
        private void OnPlaneCrashed(HitSurface surface, Vector3 point)
        {
            // Crater first, so the fire starts on the crater's floor
            if (surface == HitSurface.Ground)
                _terrain?.AddCrater(point, CRATERRADIUS, CRATERDEPTH);

            _effects?.Crash(point);

            _audio?.Stop(Sound.Engine);
            _audio?.Stop(Sound.WarningBeep);
            _audio?.PlayOneShot(Sound.Explosion);

            // Only if the crash ended the game (not on a victory lap after winning)
            if (_gameManager.State == GameState.Crashed)
            {
                _audio?.Pause(Sound.Music);
                _audio?.PlayOneShot(Sound.LoseSting);
            }
        }

        /// <summary>
        /// The last balloon collected: the win sting over the paused music.
        /// </summary>
        private void OnGameWon()
        {
            _audio?.Pause(Sound.Music);
            _audio?.PlayOneShot(Sound.WinSting);
        }

        /// <summary>
        /// A balloon collected: confetti and a pop.
        /// </summary>
        private void OnBalloonCollected(BalloonState balloon)
        {
            _effects?.BalloonPop(balloon.Position + BalloonConfettiOffset);
            _audio?.PlayOneShot(Sound.BalloonPop);
        }

        /// <summary>
        /// The sounds that follow the game every update: the warning beep while outside the play area,
        /// and the engine's pitch following the climb.
        /// </summary>
        private void UpdateAudio()
        {
            if (_audio == null || _plane == null)
                return;

            if (_gameManager.OutOfBounds)
                _audio.PlayLooping(Sound.WarningBeep);
            else
                _audio.Stop(Sound.WarningBeep);

            if (_gameManager.PlaneDestroyed)
                return;

            // ClimbAmount is already eased (it's the nose tilt), so the pitch slides up and back down by itself
            float climb = _plane.ClimbAmount;
            float pitch;
            float volume = NORMALVOLUME;
            if (climb > 0f)
            {
                pitch = MathHelper.Lerp(NORMALPITCH, ENGINECLIMBPITCH, climb);
                volume = MathHelper.Lerp(NORMALVOLUME, ENGINECLIMBVOLUME, climb);
            }
            else
            {
                pitch = MathHelper.Lerp(NORMALPITCH, ENGINEDIVEPITCH, -climb);
            }

            _audio.SetPitch(Sound.Engine, pitch);
            _audio.SetVolume(Sound.Engine, volume);
        }

        /// <summary>
        /// Debug toggles, on the function keys so the gameplay keys stay free.
        /// </summary>
        /// <returns>Whether any debug key was pressed.</returns>
        private bool HandleDebugKeys(KeyboardState kb)
        {
            // F1: next debug view
            if (kb.IsKeyPressed(Keys.F1))
                _debugView = (DebugView)(((int)_debugView + 1) % DebugViewCount);

            // F2: lighting on/off
            if (kb.IsKeyPressed(Keys.F2))
                _useLighting = !_useLighting;

            // F3: backface culling on/off
            if (kb.IsKeyPressed(Keys.F3))
            {
                _useBackfaceCulling = !_useBackfaceCulling;
                Material.CullingEnabled = _useBackfaceCulling; // so double-sided materials put back the right state
                if (_useBackfaceCulling)
                    GL.Enable(EnableCap.CullFace);
                else
                    GL.Disable(EnableCap.CullFace);
            }

            // F4: VSync on/off (off shows the real frame rate, for measuring)
            if (kb.IsKeyPressed(Keys.F4))
            {
                _useVSync = !_useVSync;
                VSync = _useVSync ? VSyncMode.On : VSyncMode.Off;
            }

            // F5: next fog mode (off, linear, exponential, exponential squared, height layer)
            if (kb.IsKeyPressed(Keys.F5) && _fog != null)
            {
                _fog.NextMode();
                UploadFog();
            }

            foreach (Keys key in DebugKeys)
            {
                if (kb.IsKeyPressed(key))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Uploads the projection matrix to every shader that uses it (on load and on resize).
        /// </summary>
        private void UploadProjection()
        {
            if (_camera == null)
                return;

            Matrix4 projection = _camera.GetProjectionMatrix();

            foreach (ShaderProgram? shader in new[] { _modelShader, _instancedShader })
            {
                if (shader == null)
                    continue;
                shader.Bind();
                shader.SetMatrix4("projection", projection);
            }

            _terrain?.SetProjection(projection);
            _effects?.SetProjection(projection);
            _skybox?.SetProjection(projection);
            _water?.SetProjection(projection, _camera.NearPlane, _camera.FarPlane);
        }

        /// <summary>
        /// Uploads the fog settings to every shader that uses them (on load, and when F5 changes the mode).
        /// </summary>
        private void UploadFog()
        {
            if (_fog == null)
                return;

            foreach (ShaderProgram? shader in new[] { _modelShader, _instancedShader })
            {
                if (shader != null)
                    _fog.Upload(shader);
            }

            _terrain?.SetFog(_fog);
            _water?.SetFog(_fog);
            _skybox?.SetFog(_fog);
            _effects?.SetFog(_fog);
        }

        #endregion
    }
}
