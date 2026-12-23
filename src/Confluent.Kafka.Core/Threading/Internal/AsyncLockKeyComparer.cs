using System.Collections.Generic;
using System.Linq;

namespace Confluent.Kafka.Core.Threading.Internal
{
    /// <summary>
    /// Compares byte array keys by content, so two messages carrying the same key share a lock.
    /// </summary>
    internal sealed class AsyncLockKeyComparer : IEqualityComparer<object>
    {
        private const int FnvOffsetBasis = unchecked((int)2166136261);
        private const int FnvPrime = 16777619;

        public static readonly AsyncLockKeyComparer Instance = new();

        private AsyncLockKeyComparer()
        { }

        public new bool Equals(object left, object right)
        {
            if (left is byte[] leftBytes && right is byte[] rightBytes)
            {
                return leftBytes.SequenceEqual(rightBytes);
            }

            return object.Equals(left, right);
        }

        public int GetHashCode(object key)
        {
            if (key is not byte[] bytes)
            {
                return key.GetHashCode();
            }

            unchecked
            {
                var hashCode = FnvOffsetBasis;

                foreach (var value in bytes)
                {
                    hashCode = (hashCode ^ value) * FnvPrime;
                }

                return hashCode;
            }
        }
    }
}
