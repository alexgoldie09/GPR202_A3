namespace GPR202_A3.Utilities
{
    /// <summary>
    /// Small maths helpers used in more than one place.
    /// </summary>
    internal static class MathUtils
    {
        #region Public API
        /// <summary>
        /// A random number between min and max. Takes the Random to use, so seeded ones (the prop scatter)
        /// stay repeatable and the rest keep their own.
        /// </summary>
        /// <param name="random">The random number generator to draw from.</param>
        /// <param name="min">The smallest value.</param>
        /// <param name="max">The largest value.</param>
        public static float RandomBetween(Random random, float min, float max) =>
            min + (float)random.NextDouble() * (max - min);

        /// <summary>
        /// How far to move towards a target this frame, so the same fraction of the gap closes each second
        /// whatever the frame rate. Use it as the amount in a Lerp.
        /// </summary>
        /// <param name="response">How quickly it catches up (higher = snappier).</param>
        /// <param name="deltaTime">Seconds since the last update.</param>
        public static float SmoothingBlend(float response, float deltaTime) => 1f - MathF.Exp(-response * deltaTime);
        #endregion
    }
}
