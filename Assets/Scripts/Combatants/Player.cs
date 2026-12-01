public class Player : Combatant
{
    public bool HasTriplicity { get; private set; }

    public void ArmTriplicity() => HasTriplicity = true;

    public bool ConsumeTriplicity()
    {
        bool armed = HasTriplicity;
        HasTriplicity = false;
        return armed;
    }
}
