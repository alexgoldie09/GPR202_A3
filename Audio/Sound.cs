namespace GPR202_A3.Audio
{
    /// <summary>
    /// Every sound in the game. AudioManager's table says which files and settings each one uses.
    /// </summary>
    internal enum Sound
    {
        /// <summary>The background track (loops).</summary>
        Music,

        /// <summary>The plane's engine (loops, pitch follows climbing and diving).</summary>
        Engine,

        /// <summary>A balloon being collected (one of three pops, picked at random).</summary>
        BalloonPop,

        /// <summary>The plane crashing.</summary>
        Explosion,

        /// <summary>Outside the play area (loops until you turn back).</summary>
        WarningBeep,

        /// <summary>Every balloon collected.</summary>
        WinSting,

        /// <summary>The game ending in a crash.</summary>
        LoseSting
    }
}
