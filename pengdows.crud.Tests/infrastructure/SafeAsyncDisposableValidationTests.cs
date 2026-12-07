using System;
using pengdows.crud.infrastructure;
using Xunit;

namespace pengdows.crud.Tests.infrastructure;

public sealed class SafeAsyncDisposableValidationTests
{
    [Fact]
    public void Dispose_WhenValidationRejects_LeavesObjectUndisposed()
    {
        var disposable = new RejectOnceDisposable();

        Assert.Throws<InvalidOperationException>(disposable.Dispose);
        Assert.False(disposable.IsDisposed);

        disposable.AllowDisposal = true;
        disposable.Dispose();
        Assert.True(disposable.IsDisposed);
    }

    private sealed class RejectOnceDisposable : SafeAsyncDisposableBase
    {
        public bool AllowDisposal { get; set; }

        protected override void ValidateDispose()
        {
            if (!AllowDisposal)
            {
                throw new InvalidOperationException("Disposal is not currently safe.");
            }
        }
    }
}
