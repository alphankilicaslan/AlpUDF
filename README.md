# AlpUDF

Hızlı UDF (UYAP Doküman Formatı) görüntüleyici. Windows 10/11.

- UDF belgelerini (ZIP içindeki `content.xml` veya ham XML) ~0,3 sn'de açar: tablolar, e-imza görselleri, hizalama, girinti, sekmeler, üst/alt bilgi.
- Gerçek A4 **sayfa görünümü** ve metin seçmek için **akış görünümü**.
- **Yazdır** (sayfa aralığı) ve **PDF olarak kaydet** (Windows'un "Microsoft Print to PDF" yazıcısıyla).
- Belgede arama, son açılanlar, klasördeki UDF'ler arasında Alt+←/→, sürükle-bırak, `.udf` çift tıkla açma.
- AlpTogether ekosistemi: otomatik güncelleme (SHA-256 doğrulamalı), log, katalog yönetimi.

## İndir

[Son sürüm: AlpUDF.exe](https://github.com/alphankilicaslan/AlpUDF/releases/latest/download/AlpUDF.exe) veya AlpTogether üzerinden.

## Mimari

- `App/` — asıl uygulama (.NET 9 WinForms, ReadyToRun). UDF → RTF dönüştürücü, RichEdit `EM_FORMATRANGE` ile sayfalama/yazdırma.
- `Launcher/` — `AlpUDF.exe` başlatıcısı (.NET Framework 4.8, Windows'ta hazır). Uygulamayı içinde taşır; .NET 9 Desktop Runtime yoksa yönetici izni olmadan `%LOCALAPPDATA%\AlpUDF\dotnet` altına sessizce indirir.
- Paylaşılan `AlpEcosystem/Shared/AlpCommon.cs` dosyasını `..\..\AlpEcosystem` yolundan bağlar.

Derleme: `./build.ps1 -Version 1.0.0`
