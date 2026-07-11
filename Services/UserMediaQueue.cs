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
    private readonly Func<QueueItem, Task> _processor;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private readonly object _lock = new();
    private QueueItem? _pendingItem;

    public UserMediaQueue(Func<QueueItem, Task> processor)
    {
        _processor = processor;
    }

    public bool Enqueue(QueueItem item)
    {
        lock (_lock)
        {
            // If the processing loop is not running (semaphore is available and no pending item)
            if (_semaphore.CurrentCount > 0 && _pendingItem == null)
            {
                // Start processing immediately in the background
                _ = StartProcessingAsync(item);
                return true;
            }

            // If we are already processing but the waiting slot is empty
            if (_pendingItem == null)
            {
                _pendingItem = item;
                return true;
            }

            // Both slots (running + waiting) are full
            return false;
        }
    }

    private async Task StartProcessingAsync(QueueItem firstItem)
    {
        QueueItem? itemToProcess = firstItem;

        while (itemToProcess != null)
        {
            await _semaphore.WaitAsync();
            try
            {
                await _processor(itemToProcess);
            }
            catch
            {
                // The processor should handle its own exceptions, 
                // but we protect the loop from unexpected crashes.
            }
            finally
            {
                _semaphore.Release();
            }

            // Pick up the next item if it exists
            lock (_lock)
            {
                itemToProcess = _pendingItem;
                _pendingItem = null; // Clear the input slot
            }
        }
    }
}
