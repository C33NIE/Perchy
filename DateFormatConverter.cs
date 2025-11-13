using System;
using System.Globalization;
using System.Windows.Data;

namespace DesktopDisplayBoard
{
    // Formats the DueDate differently depending on whether a time was chosen
    public class DateFormatConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is DateTime date)
            {
                // If time is 23:59 (we treat that as "no specific time"), show only the date
                if (date.Hour == 23 && date.Minute == 59)
                {
                    return $"📅 {date:MMM dd}";
                }
                else
                {
                    return $"⏰ {date:MMM dd • HH:mm}";
                }
            }

            return value?.ToString() ?? string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
