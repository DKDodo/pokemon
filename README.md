# PokémonMMO Saha Rehberi

PokémonMMO Godot sürümü için çevrimdışı aranabilen Türkçe Windows rehberi. [Windows x64 sürümleri](https://github.com/DKDodo/pokemon/releases)

- 487 kayıt. Yetiştirme, IV ve Nature, Shiny, Ability, Charm, NPC yumurtaları ve reset takvimi, boss, raid, BP, ekonomi ve eşya konumları.
- 268 güncel TM kaydı ve 0.938.0 arşivindeki 119 hareket. 0.961.0 rehber verisi, eski sürüm bilgileri sürüm filtresinde.
- Oyun başlatıcısının yayın hizmetiyle sürüm karşılaştırması, kategori filtreleri ve Markdown raporu.

## Derleme

Windows ve .NET 10 SDK ile proje dizininde çalıştır:

    dotnet publish SahaRehberi.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish

Tek dosya 'publish/SahaRehberi.exe'. Kurulu oyunun yayın denetimi için uygulamadaki **Kurulum klasörü** düğmesiyle 'PokemonMMO.exe' başlatıcısının klasörünü seç.

## Rehber ve sürüm bakımı

'Data/guide.json' kayıtları, yayın notlarını ve denetim referansını içerir. Bir oyun sürümü incelendiğinde ilgili kayıtların sürümünü ve kaynak açıklamasını güncelle. 'baseline' yalnızca manifest, etkin paket sırası ve takip edilen veri değerleri doğrulandıktan sonra değişir.

Uygulama sürümünü 'SahaRehberi.csproj' içindeki 'Version' alanından artır. Windows EXE iş akışı ana dala gönderilen değişiklikleri derler, paketlenmiş aramayı test eder ve EXE’yi iş akışı çıktısı olarak saklar. Proje sürümüyle eşleşen bir 'v' etiketi veya ana dalda 'release' girdisiyle başlatılan iş akışı EXE’yi GitHub Releases’a ekler.
