// System.Runtime.CompilerServices.StrongBox<T>: a reference to one value.
#nullable disable
namespace System.Runtime.CompilerServices
{
    public interface IStrongBox
    {
        object Value { get; set; }
    }

    public class StrongBox<T> : IStrongBox
    {
        public T Value;

        public StrongBox() { }
        public StrongBox(T value) { Value = value; }

        object IStrongBox.Value
        {
            get => Value;
            set => Value = (T)value;
        }
    }
}
