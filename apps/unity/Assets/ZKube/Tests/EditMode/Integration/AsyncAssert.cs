using System;
using System.Threading.Tasks;
using NUnit.Framework;

namespace ZKube.Integration.Tests
{
    public static class AsyncAssert
    {
        public static async Task<T> Throws<T>(Func<Task> action, string message = null) where T : Exception
        {
            try { await action(); }
            catch (T error) { return error; }
            Assert.Fail(message ?? "Expected " + typeof(T).Name);
            return null;
        }
    }
}
