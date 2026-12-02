namespace GPR202_A3.Collision
{
    /// <summary>
    /// What the plane hit, so the crash knows whether to leave a crater.
    /// </summary>
    internal enum HitSurface
    {
        Ground,
        Water,
        Prop,
        OutOfBounds
    }
}
