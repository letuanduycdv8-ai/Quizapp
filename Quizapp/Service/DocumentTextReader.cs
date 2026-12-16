// File: QuizApp/Services/DocumentTextReader.cs

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace QuizApp.Services;

public sealed class DocumentTextReader : IDocumentTextReader
{
    static DocumentTextReader()
    {
        // Cho phép dùng Windows-1251 trên .NET Core/.NET 5+.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>
    /// Đọc .txt hoặc .docx thành danh sách dòng.
    /// Ném: ArgumentException (đường dẫn rỗng), FileNotFoundException, NotSupportedException (sai đuôi file),
    /// InvalidDataException (.docx hỏng/mã hoá/không phải Word). Lớp gọi phải bắt và báo lỗi cho người dùng.
    /// </summary>
    public IReadOnlyList<string> ReadLines(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Đường dẫn file không được để trống.", nameof(path));

        if (!File.Exists(path))
            throw new FileNotFoundException($"Không tìm thấy file: {path}", path);

        string extension = Path.GetExtension(path).ToLowerInvariant();

        return extension switch
        {
            ".txt" => ReadTxt(path),
            ".docx" => ReadDocx(path),
            ".doc" => throw new NotSupportedException(
                "File .doc (Word cũ) chưa được hỗ trợ. Hãy mở bằng Word và lưu lại thành .docx."),
            _ => throw new NotSupportedException(
                $"Định dạng '{extension}' chưa được hỗ trợ. Chỉ hỗ trợ file .txt và .docx.")
        };
    }

    // ================= TXT =================

    private static IReadOnlyList<string> ReadTxt(string path)
    {
        byte[] bytes;

        using (FileStream stream = OpenShared(path))
        using (var memory = new MemoryStream())
        {
            stream.CopyTo(memory);
            bytes = memory.ToArray();
        }

        return SplitLines(Decode(bytes));
    }

    // Thứ tự: BOM UTF-16 -> UTF-8 (nghiêm ngặt, có/không BOM) -> Windows-1251.
    // Không có nhánh Windows-1258: bảng mã 1251 chấp nhận gần như mọi byte nên không bao giờ "thất bại",
    // nhánh 1258 đặt sau nó sẽ không thể chạy tới. File cũ lạ mã hoá: lưu lại thành UTF-8 trong Notepad.
    private static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);          // UTF-16 LE

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2); // UTF-16 BE

        int offset = bytes.Length >= 3 &&
                     bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
            ? 3
            : 0;

        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return strictUtf8.GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1251).GetString(bytes, offset, bytes.Length - offset);
        }
    }

    private static IReadOnlyList<string> SplitLines(string text) =>
        text.Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n');

    // ================= DOCX =================

    private static IReadOnlyList<string> ReadDocx(string path)
    {
        var lines = new List<string>();

        try
        {
            using FileStream stream = OpenShared(path);
            using WordprocessingDocument document = WordprocessingDocument.Open(stream, false);

            Body? body = document.MainDocumentPart?.Document?.Body;

            if (body == null)
                throw new OpenXmlPackageException("Không có phần nội dung Word.");

            ReadBlocks(body, lines);
        }
        catch (Exception ex) when (
            ex is OpenXmlPackageException or InvalidDataException or FormatException or XmlException)
        {
            throw new InvalidDataException(
                $"Không đọc được file Word '{Path.GetFileName(path)}': " +
                "file có thể bị hỏng, đặt mật khẩu, hoặc không phải định dạng .docx.",
                ex);
        }

        return lines;
    }

    // Duyệt các khối theo thứ tự: đoạn văn, bảng (đệ quy từng ô, gồm cả bảng lồng nhau),
    // và khối nội dung điều khiển (content control).
    private static void ReadBlocks(OpenXmlElement container, List<string> lines)
    {
        foreach (OpenXmlElement child in container.Elements())
        {
            switch (child)
            {
                case Paragraph paragraph:
                    lines.AddRange(GetParagraphLines(paragraph));
                    break;

                case Table table:
                    foreach (TableRow row in table.Elements<TableRow>())
                        foreach (TableCell cell in row.Elements<TableCell>())
                            ReadBlocks(cell, lines);   // mỗi đoạn trong ô là một dòng riêng
                    break;

                case SdtBlock sdt when sdt.SdtContentBlock != null:
                    ReadBlocks(sdt.SdtContentBlock, lines);
                    break;
            }
        }
    }

    // Lấy chữ theo đúng thứ tự trong đoạn. Xuống dòng mềm (Shift+Enter) tách thành dòng mới;
    // Tab thành '\t'. Không lấy số/ký hiệu tự động của danh sách; không lấy chữ đã bị xoá (track changes).
    private static IEnumerable<string> GetParagraphLines(Paragraph paragraph)
    {
        var current = new StringBuilder();

        foreach (OpenXmlElement element in paragraph.Descendants())
        {
            switch (element)
            {
                case Text text:
                    current.Append(text.Text);
                    break;

                case TabChar:
                    current.Append('\t');
                    break;

                case Break:
                case CarriageReturn:
                    yield return current.ToString();
                    current.Clear();
                    break;
            }
        }

        yield return current.ToString();
    }

    // ================= HELPERS =================

    // Cho phép đọc khi chương trình khác (Word, Notepad) đang mở file.
    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
}
