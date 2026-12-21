using System.Windows.Forms;
using LazyScout.Core;

namespace LazyScout.Win;

internal sealed class HotKeyManager : IDisposable
{
    private readonly List<HotKeyBinding> _failed = new();
    private readonly List<int> _registeredIds = new();
    private IntPtr _hwnd = IntPtr.Zero;
    private bool _disposed;

    public event Action<HotKeyId>? HotKeyPressed;

    public IReadOnlyList<HotKeyBinding> FailedBindings => _failed;

    /// <summary>
    /// Registers every binding from <see cref="HotKeyDefs.All"/> for the given window handle.
    /// Conflicts never throw: failed bindings are collected in <see cref="FailedBindings"/>.
    /// Returns the number of bindings that were successfully registered.
    /// </summary>
    public int RegisterAll(IntPtr hwnd)
    {
        UnregisterAll();
        _failed.Clear();
        if (hwnd == IntPtr.Zero)
        {
            return 0;
        }

        _hwnd = hwnd;
        int registered = 0;
        foreach (HotKeyBinding binding in HotKeyDefs.All)
        {
            bool ok = false;
            try
            {
                ok = NativeMethods.RegisterHotKey(
                    hwnd,
                    (int)binding.Id,
                    binding.Modifiers,
                    binding.VirtualKey);
            }
            catch
            {
                ok = false;
            }

            if (ok)
            {
                registered++;
                _registeredIds.Add((int)binding.Id);
            }
            else
            {
                _failed.Add(binding);
            }
        }
        return registered;
    }

    public void HandleWndProc(ref Message m)
    {
        if (m.Msg != NativeMethods.WM_HOTKEY)
        {
            return;
        }

        int id = unchecked((int)m.WParam.ToInt64());
        if (!Enum.IsDefined(typeof(HotKeyId), id))
        {
            return;
        }

        try
        {
            HotKeyPressed?.Invoke((HotKeyId)id);
        }
        catch
        {
            // A subscriber exception must never break the window procedure.
        }
    }

    public void UnregisterAll()
    {
        if (_hwnd != IntPtr.Zero)
        {
            foreach (int id in _registeredIds)
            {
                try
                {
                    NativeMethods.UnregisterHotKey(_hwnd, id);
                }
                catch
                {
                    // Best effort cleanup.
                }
            }
        }
        _registeredIds.Clear();
        _hwnd = IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        UnregisterAll();
        GC.SuppressFinalize(this);
    }
}
