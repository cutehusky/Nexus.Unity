namespace Agent.UI.Messages
{
    public interface IStreamMessageView
    {
        public bool IsStreaming { get; }
        public void FinishStreaming();
    }
}