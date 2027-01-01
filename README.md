# PokémonMMO Saha Rehberi

PokémonMMO Godot sürümü için çevrimdışı aranabilen Türkçe Windows rehberi. [Windows x64 sürümleri](https://github.com/DKDodo/pokemon/releases)

- 758 kayıt. Yetiştirme, IV ve Nature, Shiny, Ability, Charm, NPC yumurtaları ve reset takvimi, boss, raid, BP, ekonomi ve eşya konumları.
- Görevler bölümünde 259 ana hikâye, yan görev, ödül ilanı ve tesis kaydı. Her kayıt için başlangıç ve tamamlama adımları, bölge ve görev türü filtreleri.
- Heart Scale alma konumları, Sinnoh Underground giriş rotaları ve kazıdan çıkabilen 58 eşya.
- 268 güncel TM kaydı ve 0.938.0 arşivindeki 119 hareket. 0.961.0 rehber verisi, eski sürüm bilgileri sürüm filtresinde.
- Günlük yumurta farmı için sekiz duraklı kısa tur ve 30 NPC’yi kapsayan bölge rotaları.
- Ana ekrandan Driftveil’de 24 Unova BP, Johto’da 48 Frontier BP, PWT Triple kadrosu ve yumurta rotasına doğrudan erişim. Sık kullanılan kayıtlar **Kaydedilenler** bölümünde saklanır.
- TM, eşya ve NPC konumlarında bölge adları. Unova’nın Black 1 kayıtları ve Sevii Adaları ayrıca belirtilir.
- Ana ekrandaki **Güncellemeler** bölümünde tek düğmeyle oyun sunucusu ve GitHub EXE sürümü denetimi. Program iki sonucu ayrı gösterir. Oyun başlatıcısı ve Markdown raporu aynı ekrandadır.
- **Rehberi güncelle** yeni EXE’yi uygulama içinde indirip doğrular, mevcut dosyayı değiştirir ve rehberi yeniden açar. Kullanıcı ayarları ve Kaydedilenler korunur. Eski sürümlerden geçiş için v1.4.0 EXE’si bir defa indirilir.

## Derleme

Windows ve .NET 10 SDK ile proje dizininde çalıştır:

    dotnet publish SahaRehberi.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish

Tek dosya 'publish/SahaRehberi.exe'. Kurulu oyunun yayın denetimi için uygulamadaki **Kurulum klasörü** düğmesiyle 'PokemonMMO.exe' başlatıcısının klasörünü seç.

## Rehber ve sürüm bakımı

'Data/guide.json' kayıtları, yayın notlarını ve denetim referansını içerir. 'Data/egg-route.json' kısa farm ve bölge turlarını, 'Data/quests.json' görev adımlarını içerir. Bir oyun sürümü incelendiğinde ilgili kayıtların sürümünü ve kaynak açıklamasını güncelle. 'baseline' manifest, etkin paket sırası ve takip edilen veri değerleri doğrulandıktan sonra değişir.

Uygulama sürümünü 'SahaRehberi.csproj' içindeki 'Version' alanından artır. Windows EXE iş akışı ana dala gönderilen değişiklikleri derler, paketlenmiş aramayı test eder ve EXE’yi iş akışı çıktısı olarak saklar. Proje sürümüyle eşleşen bir 'v' etiketi veya ana dalda 'release' girdisiyle başlatılan iş akışı EXE’yi GitHub Releases’a ekler.
