namespace KosmoBoy.Sim;

/// <summary>
/// Ошибка файла контента: сообщение адресовано игроку и называет причину.
/// </summary>
public sealed class ContentFormatException : Exception
{
    public ContentFormatException(string message)
        : base(message)
    {
    }

    public ContentFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
