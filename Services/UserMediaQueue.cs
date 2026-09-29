namespace TelegramHandlerBot.Services;

public class QueueItem
{
    public long ChatId { get; set; }
    public long UserId { get; set; }
    public int MessageId { get; set; }
    public string FileId { get; set; } = null!;
    public bool IsPhoto { get; set; }
    public string Extension { get; set; } = null!;
    public UserSettings Settings { get; set; } = null!;
}

public class UserMediaQueue
{
    private readonly Func<QueueItem, CancellationToken, Task> _processor;
    private readonly Action? _onIdle;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private readonly object _lock = new();
    private readonly Queue<QueueItem> _whitelistQueue = new();
    private QueueItem? _pendingItem;
    private CancellationTokenSource? _activeCts;

    public UserMediaQueue(Func<QueueItem, CancellationToken, Task> processor, Action? onIdle = null)
    {
        _processor = processor;
        _onIdle = onIdle;
    }

    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return _activeCts != null || _pendingItem != null || _whitelistQueue.Count > 0;
            }
        }
    }

    public bool Enqueue(QueueItem item, bool isWhitelisted, CancellationToken globalToken)
    {
        lock (_lock)
        {
            if (isWhitelisted)
            {
                _whitelistQueue.Enqueue(item);
                if (_semaphore.CurrentCount > 0 && _activeCts == null)
                {
                    _ = StartProcessingAsync(globalToken);
                }
                return true;
            }

            // Regular user: can have at most 1 item currently processing and 1 pending item waiting.
            if (_pendingItem == null)
            {
                _pendingItem = item;
                if (_semaphore.CurrentCount > 0 && _activeCts == null)
                {
                    _ = StartProcessingAsync(globalToken);
                }
                return true;
            }

            // Both slots (running + waiting) are full
            return false;
        }
    }

    public bool CancelActiveAndPending()
    {
        bool cancelledAny = false;
        lock (_lock)
        {
            if (_pendingItem != null)
            {
                _pendingItem = null;
                cancelledAny = true;
            }

            if (_whitelistQueue.Count > 0)
            {
                _whitelistQueue.Clear();
                cancelledAny = true;
            }

            if (_activeCts != null)
            {
                try
                {
                    _activeCts.Cancel();
                    cancelledAny = true;
                }
                catch
                {
                    // Ignore
                }
            }
        }
        return cancelledAny;
    }

    private async Task StartProcessingAsync(CancellationToken globalToken)
    {
        while (true)
        {
            QueueItem? itemToProcess = null;
            CancellationTokenSource localCts;

            lock (_lock)
            {
                if (_whitelistQueue.Count > 0)
                {
                    itemToProcess = _whitelistQueue.Dequeue();
                }
                else if (_pendingItem != null)
                {
                    itemToProcess = _pendingItem;
                    _pendingItem = null;
                }

                if (itemToProcess == null)
                {
                    break; // No more items to process
                }

                _activeCts = CancellationTokenSource.CreateLinkedTokenSource(globalToken);
                localCts = _activeCts;
            }

            await _semaphore.WaitAsync();
            try
            {
                await _processor(itemToProcess, localCts.Token);
            }
            catch (OperationCanceledException)
            {
                // Handled cancellation
            }
            catch
            {
                // The processor should handle its own exceptions, 
                // but we protect the loop from unexpected crashes.
            }
            finally
            {
                _semaphore.Release();
                lock (_lock)
                {
                    localCts.Dispose();
                    if (_activeCts == localCts)
                    {
                        _activeCts = null;
                    }
                }
            }
        }

        lock (_lock)
        {
            if (!IsActive)
            {
                _onIdle?.Invoke();
            }
        }
    }
}
