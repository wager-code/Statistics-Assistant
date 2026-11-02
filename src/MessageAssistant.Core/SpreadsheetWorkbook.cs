using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
namespace MessageAssistant.Core;

// Shared OOXML transport. All text is literal, IDs keep their leading zeroes.
internal static class SpreadsheetWorkbook
{
 private const string Ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
 private const string Rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
 public static byte[] Write(params (string Name,IEnumerable<object?[]> Rows)[] sheets)
 {
  using var output=new MemoryStream();
  using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true)){
   Part(zip,"[Content_Types].xml",x=>{x.WriteStartElement("Types","http://schemas.openxmlformats.org/package/2006/content-types");Element(x,"Default",("Extension","rels"),("ContentType","application/vnd.openxmlformats-package.relationships+xml"));Element(x,"Default",("Extension","xml"),("ContentType","application/xml"));Element(x,"Override",("PartName","/xl/workbook.xml"),("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"));for(int i=1;i<=sheets.Length;i++)Element(x,"Override",("PartName",$"/xl/worksheets/sheet{i}.xml"),("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"));x.WriteEndElement();});
   Part(zip,"_rels/.rels",x=>{x.WriteStartElement("Relationships","http://schemas.openxmlformats.org/package/2006/relationships");Element(x,"Relationship",("Id","rId1"),("Type",Rel+"/officeDocument"),("Target","xl/workbook.xml"));x.WriteEndElement();});
   Part(zip,"xl/workbook.xml",x=>{x.WriteStartElement("workbook",Ns);x.WriteAttributeString("xmlns","r",null,Rel);x.WriteStartElement("sheets");for(int i=0;i<sheets.Length;i++){x.WriteStartElement("sheet");x.WriteAttributeString("name",sheets[i].Name);x.WriteAttributeString("sheetId",(i+1).ToString());x.WriteAttributeString("r","id",Rel,"rId"+(i+1));x.WriteEndElement();}x.WriteEndElement();x.WriteEndElement();});
   Part(zip,"xl/_rels/workbook.xml.rels",x=>{x.WriteStartElement("Relationships","http://schemas.openxmlformats.org/package/2006/relationships");for(int i=1;i<=sheets.Length;i++)Element(x,"Relationship",("Id","rId"+i),("Type",Rel+"/worksheet"),("Target",$"worksheets/sheet{i}.xml"));x.WriteEndElement();});
   for(int n=0;n<sheets.Length;n++){
    int index=n;
    Part(zip,$"xl/worksheets/sheet{n+1}.xml",x=>{
     x.WriteStartElement("worksheet",Ns);x.WriteStartElement("sheetViews");x.WriteStartElement("sheetView");x.WriteAttributeString("workbookViewId","0");Element(x,"pane",("ySplit","1"),("topLeftCell","A2"),("activePane","bottomLeft"),("state","frozen"));x.WriteEndElement();x.WriteEndElement();
     x.WriteStartElement("cols");Element(x,"col",("min","1"),("max","32"),("width","23"),("customWidth","1"));x.WriteEndElement();
     x.WriteStartElement("sheetData");int rowNumber=0;
     foreach(var row in sheets[index].Rows){if(++rowNumber>1048576||row.Length>16384)throw new InvalidOperationException("记录超过Excel行列上限，请缩小范围或使用JSON。");x.WriteStartElement("row");x.WriteAttributeString("r",rowNumber.ToString());for(int i=0;i<row.Length;i++){
      x.WriteStartElement("c");x.WriteAttributeString("r",Column(i)+rowNumber);
      if(row[i] is int or long or decimal)x.WriteElementString("v",Convert.ToString(row[i],CultureInfo.InvariantCulture));
      else{string text=RecordAuditExport.XmlSafe(row[i]?.ToString()??"");if(text.Length>32767)throw new InvalidOperationException("字段超过Excel单元格上限，请使用JSON保留完整内容。");x.WriteAttributeString("t","inlineStr");x.WriteStartElement("is");x.WriteStartElement("t");x.WriteAttributeString("xml","space","http://www.w3.org/XML/1998/namespace","preserve");x.WriteString(text);x.WriteEndElement();x.WriteEndElement();}
      x.WriteEndElement();
     }x.WriteEndElement();}x.WriteEndElement();x.WriteEndElement();
    });
   }
  }return output.ToArray();
 }
 private static string Column(int value){string result="";for(value++;value>0;value=(value-1)/26)result=(char)('A'+(value-1)%26)+result;return result;}
 private static void Part(ZipArchive zip,string path,Action<XmlWriter> action){using var stream=zip.CreateEntry(path,CompressionLevel.Optimal).Open();using var x=XmlWriter.Create(stream,new XmlWriterSettings{Encoding=new UTF8Encoding(false)});x.WriteStartDocument();action(x);x.WriteEndDocument();}
 private static void Element(XmlWriter x,string name,params (string Key,string Value)[] attributes){x.WriteStartElement(name);foreach(var pair in attributes)x.WriteAttributeString(pair.Key,pair.Value);x.WriteEndElement();}
}
