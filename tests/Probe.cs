using System;
using System.Threading.Tasks;
using Windows.Media.Control;
using Windows.Media.Ocr;
class Probe {
 static async Task Check() {
  var m = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
  Console.WriteLine("Media manager: " + (m != null));
  Console.WriteLine("OCR languages: " + OcrEngine.AvailableRecognizerLanguages.Count);
 }
 [STAThread] static void Main() { Check().GetAwaiter().GetResult(); }
}
