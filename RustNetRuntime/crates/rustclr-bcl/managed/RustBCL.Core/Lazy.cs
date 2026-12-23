using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace System.Threading
{
    public enum LazyThreadSafetyMode { None = 0, PublicationOnly = 1, ExecutionAndPublication = 2 }
}

namespace System
{
    /// <summary>A value made when it is first asked for.</summary>
    [DebuggerDisplay("ThreadSafetyMode={Mode}, IsValueCreated={IsValueCreated}, IsValueFaulted={IsValueFaulted}, Value={ValueForDebugDisplay}")]
    public class Lazy<T>
    {
        /// <summary>Why there is no value, for whoever asks again.</summary>
        sealed class Failed { internal ExceptionDispatchInfo With; }

        // How to make it: a Func<T>, this type for its constructor, null while
        // that runs, a Failed after it threw. Not read once there is a value.
        object how;
        readonly object gate;
        readonly LazyThreadSafetyMode mode;
        bool made;
        T value;

        public Lazy() : this(true) { }
        public Lazy(bool isThreadSafe) : this(isThreadSafe ? LazyThreadSafetyMode.ExecutionAndPublication : LazyThreadSafetyMode.None) { }
        public Lazy(LazyThreadSafetyMode mode) : this(typeof(T), mode) { }
        public Lazy(T value) { this.value = value; made = true; }
        public Lazy(Func<T> valueFactory) : this(valueFactory, true) { }
        public Lazy(Func<T> valueFactory, bool isThreadSafe) : this(valueFactory, isThreadSafe ? LazyThreadSafetyMode.ExecutionAndPublication : LazyThreadSafetyMode.None) { }
        public Lazy(Func<T> valueFactory, LazyThreadSafetyMode mode) : this((object)valueFactory ?? throw new ArgumentNullException(nameof(valueFactory)), mode) { }

        Lazy(object how, LazyThreadSafetyMode mode)
        {
            if (mode < LazyThreadSafetyMode.None || mode > LazyThreadSafetyMode.ExecutionAndPublication)
                throw new ArgumentOutOfRangeException(nameof(mode), "The mode argument specifies an invalid value.");
            this.how = how;
            this.mode = mode;
            if (mode == LazyThreadSafetyMode.ExecutionAndPublication) gate = new object();
        }

        internal LazyThreadSafetyMode? Mode => made ? null : mode;
        internal bool IsValueFaulted => !made && how is Failed;
        internal T ValueForDebugDisplay => made ? value : default;
        public bool IsValueCreated => made;
        public T Value => made ? value : Made();
        public override string ToString() => made ? Value.ToString() : "Value is not created.";

        static T Build()
        {
            try { return Activator.CreateInstance<T>(); }
            catch (MissingMethodException) { throw new MissingMemberException("The lazily-initialized type does not have a public, parameterless constructor."); }
        }

        T Made()
        {
            if (mode == LazyThreadSafetyMode.PublicationOnly)
            {
                // Several may make one; the first to finish has made it.
                T one = how is Func<T> make ? make() : Build();
                lock (this) if (!made) { value = one; made = true; }
                return value;
            }
            if (gate == null) return Once();
            lock (gate) return made ? value : Once();
        }

        T Once()
        {
            if (how is Failed before) before.With.Throw();
            if (how is not Func<T> make)
            {
                if (how == null) throw new InvalidOperationException("ValueFactory attempted to access the Value property of this instance.");
                value = Build();
            }
            else
            {
                how = null;
                try { value = make(); }
                catch (Exception e) { how = new Failed { With = ExceptionDispatchInfo.Capture(e) }; throw; }
            }
            how = null;
            made = true;
            return value;
        }
    }
}
