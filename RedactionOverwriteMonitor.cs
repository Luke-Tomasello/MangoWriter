namespace MangoWriter
{
    public class RedactionOverwriteMonitor
    {
        private readonly string? _id;
        private readonly RichTextBox _textbox;
        private bool _isTracking;
        public RedactionOverwriteMonitor(RichTextBox textbox, string? id)
        {
            _textbox = textbox ?? throw new ArgumentNullException(nameof(textbox));
            _id = id;
            _isTracking = false;
        }

        public bool HasRedactions()
        {
            return _textbox.Text.Contains('\u2588');
        }

        // Returns true only if `filename` matches `_id` (case-insensitive).
        public bool Overwrite(string filename)
        {
            if (string.IsNullOrEmpty(filename) || string.IsNullOrEmpty(_id))
                return false;

            return string.Equals(filename, _id, StringComparison.OrdinalIgnoreCase);
        }

        public void StartTracking()
        {
            _isTracking = true;
        }

        public void EndTracking()
        {
            _isTracking = false;
        }

        public bool CheckWarning()
        {
            return _isTracking && HasRedactions();
        }
    }
}

namespace MangoWriter
{
    public partial class MainForm
    {
        private RedactionOverwriteMonitor _redactionMonitor = new RedactionOverwriteMonitor(new RichTextBox(), null);
    }
}