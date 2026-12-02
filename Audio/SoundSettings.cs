namespace GPR202_A3.Audio
{
    /// <summary>
    /// Represents the settings for a sound. The AudioManager's table says which files and settings each one uses.
    /// Uses init-only properties so the settings can be set in a single object initializer, and then passed around without being changed.
    /// </summary>
    internal class SoundSettings
    {
        #region Public Fields
        /// <summary>
        /// The .wav files, relative to the Resource folder. With more than one, a random one plays each time.
        /// </summary>
        public string[] Files { get; init; } = [];

        /// <summary>
        /// Volume, 0 to 1. Calls can scale it further.
        /// </summary>
        public float Volume { get; init; } = 1f;

        /// <summary>
        /// Whether it loops. Looping sounds get their own source and are started and stopped by name.
        /// </summary>
        public bool Looping { get; init; }

        /// <summary>
        /// How far the pitch can randomly move each play (0.05 = anywhere from 0.95 to 1.05). One-shots only.
        /// </summary>
        public float PitchVariation { get; init; }
        #endregion
    }
}
