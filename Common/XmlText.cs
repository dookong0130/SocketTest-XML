using System;
using System.IO;
using System.Xml;

namespace SocketTest
{
    // XML 표시와 송신용 직렬화를 분리한다.
    internal static class XmlText
    {
        // 네임스페이스와 관계없이 첫 Command 요소의 값을 표시한다.
        public static string GetCommand(string xml)
        {
            try
            {
                var doc = new XmlDocument();
                doc.XmlResolver = null;
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                using (var input = new StringReader(xml))
                using (var reader = XmlReader.Create(input, settings))
                {
                    doc.Load(reader);
                }
                var node = doc.SelectSingleNode("//*[local-name()='messageName']");
                return node == null ? "(not found)" : node.InnerText;
            }
            catch (XmlException)
            {
                return "(invalid XML)";
            }
        }

        public static XmlDocument Parse(string xml)
        {
            var doc = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
            using (var input = new StringReader(xml))
            using (var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                doc.Load(reader);
            return doc;
        }
        static XmlNode HeaderNode(XmlDocument doc, string name)
        {
            return doc.SelectSingleNode("/*[local-name()='message']/*[local-name()='header']/*[local-name()='" + name + "']");
        }
        public static string Header(XmlDocument doc, string name)
        {
            var node = HeaderNode(doc, name);
            return node == null ? "" : node.InnerText;
        }
        public static string Describe(string xml)
        {
            try
            {
                var doc = Parse(xml);
                var code = doc.SelectSingleNode("/*[local-name()='message']/*[local-name()='return']/*[local-name()='returnCode']");
                var msg = doc.SelectSingleNode("/*[local-name()='message']/*[local-name()='return']/*[local-name()='returnMessage']");
                return Header(doc, "messageName") + " | " + Header(doc, "transactionId") + " | " + Header(doc, "timeStamp") + " | " + (code == null ? "" : code.InnerText) + " " + (msg == null ? "" : msg.InnerText);
            }
            catch (XmlException)
            {
                return "(invalid XML)";
            }
        }
        // 원본 템플릿은 변경하지 않고 송신용 복사본의 헤더만 수정한다.
        public static string Prepare(string xml, string id, string format)
        {
            var doc = Parse(xml);
            if (id != null)
            {
                var node = HeaderNode(doc, "transactionId");
                if (node == null)
                {
                    throw new InvalidOperationException("Missing transactionId element");
                }
                node.InnerText = id;
            }
            if (format != null)
            {
                var node = HeaderNode(doc, "timeStamp");
                if (node == null)
                {
                    throw new InvalidOperationException("Missing timeStamp element");
                }
                node.InnerText = DateTime.Now.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
            }
            return doc.OuterXml;
        }
        public static string Format(string xml, bool indent)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                return xml;
            }

            try
            {
                var doc = new XmlDocument();
                doc.XmlResolver = null;
                var readerSettings = new XmlReaderSettings();
                readerSettings.DtdProcessing = DtdProcessing.Prohibit;
                readerSettings.XmlResolver = null;
                using (var input = new StringReader(xml))
                using (var reader = XmlReader.Create(input, readerSettings))
                {
                    doc.Load(reader);
                }

                // 기존 XML 선언을 유지한다. StringWriter의 UTF-16 선언으로 바꾸지 않는다.
                var declaration = doc.FirstChild as XmlDeclaration;
                var settings = new XmlWriterSettings();
                settings.Indent = indent;
                settings.IndentChars = "    ";
                settings.NewLineChars = Environment.NewLine;
                settings.NewLineHandling = NewLineHandling.Entitize;
                settings.OmitXmlDeclaration = true;
                using (var output = new StringWriter())
                {
                    using (var writer = XmlWriter.Create(output, settings))
                    {
                        doc.Save(writer);
                    }
                    return (declaration == null ? "" : declaration.OuterXml +
                        (indent ? Environment.NewLine : "")) + output.ToString();
                }
            }
            catch (XmlException)
            {
                // 미완성 또는 비정상 XML도 테스트할 수 있도록 원본을 유지한다.
                return xml;
            }
        }
    }
}
