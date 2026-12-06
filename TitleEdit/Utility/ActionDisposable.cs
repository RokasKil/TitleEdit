using System;

namespace TitleEdit.Utility;

public class ActionDisposable(Action action) : IDisposable
{
    public void Dispose() => action?.Invoke();
}