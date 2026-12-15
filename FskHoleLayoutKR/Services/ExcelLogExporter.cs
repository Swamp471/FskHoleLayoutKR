using System.Collections.Generic;
using ClosedXMLFSK.Excel;
using FskHoleLayoutKR.Models;

namespace FskHoleLayoutKR.Services
{
    /// <summary>
    /// Экспорт журнала обработки в настоящий .xlsx-файл.
    /// </summary>
    public static class ExcelLogExporter
    {
        public static void Export(IEnumerable<ProcessingLogEntry> entries, string filePath)
        {
            using (var workbook = new XLWorkbook())
            {
                var sheet = workbook.AddWorksheet("Журнал");

                string[] headers =
                {
                    "Id задания",
                    "Раздел",
                    "Идентификатор задания",
                    "Тип отверстия",
                    "id отверстия КР",
                    "Результат",
                    "Примечания",
                    "Причина (тест)"
                };

                for (int i = 0; i < headers.Length; i++)
                    sheet.Cell(1, i + 1).Value = headers[i];

                int row = 2;
                foreach (ProcessingLogEntry entry in entries)
                {
                    sheet.Cell(row, 1).Value = entry.TaskElementId;
                    sheet.Cell(row, 2).Value = entry.Section;
                    sheet.Cell(row, 3).Value = entry.Identifier;
                    sheet.Cell(row, 4).Value = entry.OpeningType;
                    sheet.Cell(row, 5).Value = entry.OpeningElementId;
                    sheet.Cell(row, 6).Value = entry.StatusText;
                    sheet.Cell(row, 7).Value = entry.NotesText;
                    sheet.Cell(row, 8).Value = entry.TestReason ?? string.Empty;
                    row++;
                }

                sheet.Range(1, 1, 1, headers.Length).Style.Font.Bold = true;
                sheet.Columns().AdjustToContents();

                // Временный тестовый столбец: не растягиваем его на всю ширину листа.
                sheet.Column(headers.Length).Width = 80;

                workbook.SaveAs(filePath);
            }
        }
    }
}
