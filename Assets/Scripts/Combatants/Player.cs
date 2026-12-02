public class Player : Combatant
{
    public MapRunState Run { get; internal set; }
    public bool HasRelic(RelicId relic) => Run != null && Run.HasRelic(relic);

    public bool HasTriplicity { get; private set; }

    public void ArmTriplicity() => HasTriplicity = true;

    public bool ConsumeTriplicity()
    {
        bool armed = HasTriplicity;
        HasTriplicity = false;
        return armed;
    }
}
