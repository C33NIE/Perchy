using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Xml.Serialization;

namespace DesktopDisplayBoard
{
    public partial class MainWindow : Window
    {
        private readonly string _savePath;

        public ObservableCollection<TaskItem> Tasks { get; private set; }

        public MainWindow()
        {
            InitializeComponent();

            Tasks = new ObservableCollection<TaskItem>();
            DataContext = this;

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string folder = Path.Combine(appData, "DesktopDisplayBoard");
            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }

            _savePath = Path.Combine(folder, "tasks.xml");

            LoadTasks();
        }

        // Drag the borderless window around
        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            SaveTasks();
            Close();
        }

        // Toggle the add-task panel show/hide
        private void ToggleAddPanel_Click(object sender, RoutedEventArgs e)
        {
            if (AddTaskPanel.Visibility == Visibility.Visible)
            {
                AddTaskPanel.Visibility = Visibility.Collapsed;
            }
            else
            {
                AddTaskPanel.Visibility = Visibility.Visible;
                TaskTitleBox.Focus();
            }
        }

        // Show/hide time input based on checkbox
        private void IncludeTimeCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (IncludeTimeCheckBox.IsChecked == true)
            {
                DueTimeBox.Visibility = Visibility.Visible;
            }
            else
            {
                DueTimeBox.Visibility = Visibility.Collapsed;
            }
        }

        private void AddTask_Click(object sender, RoutedEventArgs e)
        {
            string title = TaskTitleBox.Text.Trim();
            if (string.IsNullOrEmpty(title))
            {
                MessageBox.Show("Please enter a task title.");
                return;
            }

            DateTime date = DateTime.Today;
            if (DueDatePicker.SelectedDate.HasValue)
            {
                date = DueDatePicker.SelectedDate.Value;
            }

            // Only parse time if checkbox is checked
            if (IncludeTimeCheckBox.IsChecked == true)
            {
                TimeSpan time;
                if (TimeSpan.TryParse(DueTimeBox.Text, out time))
                {
                    date = date.Date + time;
                }
                else
                {
                    MessageBox.Show("Time format should be HH:mm, e.g. 14:30.");
                    return;
                }
            }
            else
            {
                // Use 23:59 to indicate "no specific time" (date-only)
                date = date.Date.AddHours(23).AddMinutes(59);
            }

            Tasks.Add(new TaskItem
            {
                Title = title,
                DueDate = date,
                IsDone = false
            });

            // Reset input + hide panel
            TaskTitleBox.Text = string.Empty;
            IncludeTimeCheckBox.IsChecked = false;
            DueTimeBox.Text = "17:00";
            AddTaskPanel.Visibility = Visibility.Collapsed;

            SaveTasks();
        }

        private void DeleteTask_Click(object sender, RoutedEventArgs e)
        {
            var fe = sender as FrameworkElement;
            if (fe != null)
            {
                var task = fe.DataContext as TaskItem;
                if (task != null)
                {
                    Tasks.Remove(task);
                    SaveTasks();
                }
            }
        }

        private void TaskCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            // When you check/uncheck a task, just save the list again
            SaveTasks();
        }

        // NEW: clicking the task card toggles completion
        private void TaskCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var border = sender as Border;
            if (border?.DataContext is TaskItem task)
            {
                task.IsDone = !task.IsDone;
                SaveTasks();
            }

            // prevent this click from also trying to drag the whole window
            e.Handled = true;
        }

        private void LoadTasks()
        {
            try
            {
                if (File.Exists(_savePath))
                {
                    using (var stream = File.OpenRead(_savePath))
                    {
                        var serializer = new XmlSerializer(typeof(ObservableCollection<TaskItem>));
                        var loaded = (ObservableCollection<TaskItem>)serializer.Deserialize(stream);
                        if (loaded != null)
                        {
                            foreach (var task in loaded)
                            {
                                Tasks.Add(task);
                            }
                        }
                    }
                }
            }
            catch
            {
                // ignore corrupt or unreadable file
            }
        }

        private void SaveTasks()
        {
            try
            {
                var serializer = new XmlSerializer(typeof(ObservableCollection<TaskItem>));
                using (var stream = File.Create(_savePath))
                {
                    serializer.Serialize(stream, Tasks);
                }
            }
            catch
            {
                // ignore save errors for now
            }
        }

        // Extra safety: save on close (shutdown, Alt+F4, etc.)
        protected override void OnClosing(CancelEventArgs e)
        {
            SaveTasks();
            base.OnClosing(e);
        }
    }
}
