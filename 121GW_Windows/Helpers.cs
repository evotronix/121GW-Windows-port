using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace _121GW
{
    public class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void Raise([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }
    }

    public static class ArrExt
    {
        public static T? Safe<T>(this T[] arr, int i) where T : class
            => i >= 0 && i < arr.Length ? arr[i] : null;
        public static T SafeVal<T>(this T[] arr, int i, T fallback)
            => i >= 0 && i < arr.Length ? arr[i] : fallback;
    }

    public static class Theme
    {
        public static readonly Color LcdBg = Color.FromRgb(0xB8, 0xC7, 0xB2);
        public static readonly Color LcdInk = Color.FromRgb(0x1F, 0x24, 0x1F);
        public static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xFF));
        public static readonly Brush Orange = new SolidColorBrush(Color.FromRgb(0xFF, 0x95, 0x00));
    }
}
