using System.Collections.Generic;
using System.Linq;
using ClosedXMLFSK.Excel;
using FskHoleLayoutKR.Models;

namespace FskHoleLayoutKR.Services
{
    /// <summary>
    /// Экспорт журнала обработки в настоящий .xlsx-файл.
    /// </summary>
    public static class ExcelLogExporter
    {
        private static readonly string[] Headers =
        {
            "Id задания",
            "Раздел",
            "Модель задания",
            "Идентификатор задания",
            "Тип отверстия",
            "id отверстия КР",
            "Результат",
            "Примечания",
            "Причина (тест)"
        };

        public static void Export(IEnumerable<ProcessingLogEntry> entries, string filePath)
        {
            var allEntries = entries == null
                ? new List<ProcessingLogEntry>()
                : entries.ToList();

            // Лист 1 — то, что видно в окне с отжатой галочкой «Показать весь отчёт».
            // Лист 2 — остальные строки (стена или плита не найдена в радиусе поиска).
            var mainEntries = allEntries.Where(e => !e.HostMissing).ToList();
            var hostMissingEntries = allEntries.Where(e => e.HostMissing).ToList();

            using (var workbook = new XLWorkbook())
            {
                WriteSheet(workbook.AddWorksheet("Журнал"), mainEntries);
                WriteSheet(workbook.AddWorksheet("Конструкция не найдена"), hostMissingEntries);
                workbook.SaveAs(filePath);
            }
        }

        private static void WriteSheet(IXLWorksheet sheet, IList<ProcessingLogEntry> entries)
        {
            for (int i = 0; i < Headers.Length; i++)
                sheet.Cell(1, i + 1).Value = Headers[i];

            int row = 2;
            foreach (ProcessingLogEntry entry in entries)
            {
                sheet.Cell(row, 1).Value = entry.TaskElementId;
                sheet.Cell(row, 2).Value = entry.Section;
                sheet.Cell(row, 3).Value = entry.ModelName;
                sheet.Cell(row, 4).Value = entry.Identifier;
                sheet.Cell(row, 5).Value = entry.OpeningType;
                sheet.Cell(row, 6).Value = entry.OpeningElementId;
                sheet.Cell(row, 7).Value = entry.StatusText;
                sheet.Cell(row, 8).Value = entry.NotesText;
                sheet.Cell(row, 9).Value = entry.TestReason ?? string.Empty;
                row++;
            }

            sheet.Range(1, 1, 1, Headers.Length).Style.Font.Bold = true;
            sheet.Columns().AdjustToContents();

            // Временный тестовый столбец: не растягиваем его на всю ширину листа.
            sheet.Column(Headers.Length).Width = 80;
        }
    }
}
