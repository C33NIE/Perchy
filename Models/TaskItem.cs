using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Serialization;

namespace DesktopDisplayBoard.Models
{
    /// <summary>A task on the user's own board. Personal, or received from a teammate (IsAssigned).</summary>
    public class TaskItem : INotifyPropertyChanged
    {
        private string _title = "";
        private string _notes = "";
        private DateTime? _dueDate;
        private bool _hasTime;
        private bool _isDone;
        private bool _isImportant;
        private bool _isNew;
        private bool _isDoing;
        private DateTime? _completedAt;
        private string _assignmentId;
        private string _assignedById;
        private string _assignedByName;

        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        public string Title { get => _title; set => Set(ref _title, value ?? ""); }

        public string Notes
        {
            get => _notes;
            set { if (Set(ref _notes, value ?? "")) Raise(nameof(HasNotes)); }
        }

        public DateTime? DueDate
        {
            get => _dueDate;
            set { if (Set(ref _dueDate, value)) RefreshDue(); }
        }

        /// <summary>False means the due date is a whole day (time part ignored).</summary>
        public bool HasTime
        {
            get => _hasTime;
            set { if (Set(ref _hasTime, value)) RefreshDue(); }
        }

        public bool IsDone
        {
            get => _isDone;
            set { if (Set(ref _isDone, value)) RefreshDue(); }
        }

        public bool IsImportant { get => _isImportant; set => Set(ref _isImportant, value); }

        /// <summary>In the "Doing" column of the board (not done yet, being worked on).</summary>
        public bool IsDoing { get => _isDoing; set => Set(ref _isDoing, value); }

        /// <summary>Just arrived from a teammate and not looked at yet.</summary>
        public bool IsNew { get => _isNew; set => Set(ref _isNew, value); }

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public DateTime? CompletedAt { get => _completedAt; set => Set(ref _completedAt, value); }

        // ── Team assignment link (null for personal tasks) ─────────────
        public string AssignmentId
        {
            get => _assignmentId;
            set { if (Set(ref _assignmentId, value)) Raise(nameof(IsAssigned)); }
        }
        public string AssignedById { get => _assignedById; set => Set(ref _assignedById, value); }
        public string AssignedByName { get => _assignedByName; set => Set(ref _assignedByName, value); }

        /// <summary>UpdatedAt of the assignment when we last copied it, so later edits by the sender flow in.</summary>
        public DateTime AssignmentStamp { get; set; }

        // ── Display helpers ────────────────────────────────────────────
        [XmlIgnore] public bool IsAssigned => !string.IsNullOrEmpty(AssignmentId);
        [XmlIgnore] public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
        [XmlIgnore] public bool HasDueDate => DueDate.HasValue;
        [XmlIgnore] public string DueText => FormatDue(DueDate, HasTime, IsDone);
        [XmlIgnore] public string DueStatus => GetDueStatus(DueDate, HasTime, IsDone);
        [XmlIgnore] public bool IsOverdue => DueStatus == "Overdue";
        [XmlIgnore] public bool IsDueToday => DueStatus == "Today";
        [XmlIgnore] public bool HasMeta => HasDueDate || IsAssigned || HasNotes || IsNew;

        public void RefreshDue()
        {
            Raise(nameof(HasDueDate));
            Raise(nameof(DueText));
            Raise(nameof(DueStatus));
            Raise(nameof(IsOverdue));
            Raise(nameof(IsDueToday));
            Raise(nameof(HasMeta));
        }

        /// <summary>Fixes up tasks saved by older versions of the app.</summary>
        public void Migrate()
        {
            if (string.IsNullOrEmpty(Id)) Id = Guid.NewGuid().ToString("N");
            if (DueDate.HasValue)
            {
                var d = DueDate.Value;
                if (d == DateTime.MinValue) { DueDate = null; return; }
                // old versions used 23:59 to mean "date only"
                if (d.Hour == 23 && d.Minute == 59) { DueDate = d.Date; HasTime = false; }
                else if (!HasTime && d.TimeOfDay != TimeSpan.Zero) HasTime = true;
            }
        }

        public static string GetDueStatus(DateTime? due, bool hasTime, bool isDone)
        {
            if (isDone) return "Done";
            if (!due.HasValue) return "None";
            var d = due.Value;
            var today = DateTime.Today;
            if (hasTime ? d < DateTime.Now : d.Date < today) return "Overdue";
            if (d.Date == today) return "Today";
            if (d.Date == today.AddDays(1)) return "Soon";
            return "Later";
        }

        public static string FormatDue(DateTime? due, bool hasTime, bool isDone)
        {
            if (!due.HasValue) return "";
            var d = due.Value;
            var today = DateTime.Today;
            var culture = CultureInfo.CurrentCulture;
            string day;
            int diff = (d.Date - today).Days;
            if (diff == 0) day = "Today";
            else if (diff == 1) day = "Tomorrow";
            else if (diff == -1) day = "Yesterday";
            else if (diff > 1 && diff < 7) day = d.ToString("dddd", culture);
            else day = d.ToString(d.Year == today.Year ? "d MMM" : "d MMM yyyy", culture);

            string text = hasTime ? day + ", " + d.ToString("t", culture) : day;
            if (!isDone && GetDueStatus(due, hasTime, false) == "Overdue") text = "Overdue · " + text;
            return text;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void Raise([CallerMemberName] string name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }
    }
}
