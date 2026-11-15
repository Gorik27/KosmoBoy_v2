namespace KosmoBoy.Sim;

/// <summary>Идентификатор стороны сценария: «player», «enemy» и т. п.</summary>
public readonly record struct SideId
{
    public SideId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Идентификатор стороны не может быть пустым.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public override string ToString() => Value ?? string.Empty;
}
