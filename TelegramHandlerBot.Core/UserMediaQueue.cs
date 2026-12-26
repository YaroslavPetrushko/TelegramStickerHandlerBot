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
    public CancellationToken CancellationToken { get; set; }
    public Telegram.Bot.Types.Sticker? RawSticker { get; set; }
    public bool IsUpscaleRequest { get; init; }
}

public class UserMediaQueue
{
    private readonly Func<QueueItem, CancellationToken, Task> _processor;
    private readonly Action? _onIdle;
    private readonly Lock _lock = new();
    private readonly Queue<QueueItem> _queue = new();
    private QueueItem? _currentlyProcessingItem;
    private bool _isWorkerRunning;
    private bool _isDetached;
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
                return _currentlyProcessingItem != null || _queue.Count > 0;
            }
        }
    }

    public bool TryEnqueue(QueueItem item, bool isWhitelisted, int maxQueueLimit, out bool isFull)
    {
        lock (_lock)
        {
            if (_isDetached)
            {
                isFull = false;
                return false; // Queue has been detached; caller should re-acquire from dictionary
            }

            // Regular user: at most maxQueueLimit in flight (processing + waiting in queue)
            int limit = maxQueueLimit > 0 ? maxQueueLimit : 2;
            int inFlightCount = (_currentlyProcessingItem != null ? 1 : 0) + _queue.Count;
            if (!isWhitelisted && inFlightCount >= limit)
            {
                isFull = true;
                return true;
            }

            _queue.Enqueue(item);
            isFull = false;

            if (!_isWorkerRunning)
            {
                _isWorkerRunning = true;
                _ = ProcessQueueAsync();
            }

            return true;
        }
    }

    public bool CancelActiveAndPending()
    {
        lock (_lock)
        {
            bool cancelledAny = false;

            if (_queue.Count > 0)
            {
                _queue.Clear();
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

            return cancelledAny;
        }
    }

    public bool TryDetach()
    {
        lock (_lock)
        {
            if (IsActive)
            {
                return false;
            }

            _isDetached = true;
            return true;
        }
    }

    private async Task ProcessQueueAsync()
    {
        while (true)
        {
            QueueItem itemToProcess;
            CancellationTokenSource activeCts;

            lock (_lock)
            {
                if (_queue.Count == 0)
                {
                    _currentlyProcessingItem = null;
                    _isWorkerRunning = false;
                    break;
                }

                itemToProcess = _queue.Dequeue();
                _currentlyProcessingItem = itemToProcess;
                _activeCts = CancellationTokenSource.CreateLinkedTokenSource(itemToProcess.CancellationToken);
                activeCts = _activeCts;
            }

            try
            {
                await _processor(itemToProcess, activeCts.Token);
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
                lock (_lock)
                {
                    activeCts.Dispose();
                    if (_activeCts == activeCts)
                    {
                        _activeCts = null;
                    }
                    if (_currentlyProcessingItem == itemToProcess)
                    {
                        _currentlyProcessingItem = null;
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
