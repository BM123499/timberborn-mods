using System;

namespace TimberReload.Core
{
    /// <summary>Takes something from at most one target at a time, and always gives it back to the same one.</summary>
    public sealed class Hold<T> where T : class
    {
        private readonly Action<T> _take;
        private readonly Action<T> _release;

        public Hold(Action<T> take, Action<T> release)
        {
            _take = take;
            _release = release;
        }

        public T Held { get; private set; }

        /// <summary>Holds <paramref name="target"/>; null lets go.</summary>
        public void Set(T target)
        {
            if (ReferenceEquals(target, Held))
            {
                return;
            }

            if (Held != null)
            {
                _release(Held);
            }

            Held = target;
            if (target != null)
            {
                _take(target);
            }
        }
    }
}
