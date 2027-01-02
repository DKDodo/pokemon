# PokémonMMO Saha Rehberi

PokémonMMO Godot sürümü için çevrimdışı aranabilen Türkçe Windows rehberi. [Windows x64 sürümleri](https://github.com/DKDodo/pokemon/releases)

- 829 kayıt. Yetiştirme, IV ve Nature, Shiny, Ability, Charm, NPC yumurtaları ve reset takvimi, boss, raid, BP, ekonomi ve eşya konumları.
- **Region Farm** bölümünde Johto, Kanto, Sinnoh ve Unova (Black 2) için konum, şart ve oranlarla yedişer bulgu yer alır. Her bölgenin bir para rotası ve bir nadir Pokémon av rotası vardır. Bölge filtresi ile istediğin turları açabilirsin.
- **Az Bilinenler** bölümünde 21 kayıt bulunur. Fenomen IV’leri, Rock Smash ganimetleri, National Park yarışması, Raikou ve Entei takibi, EXP bonusları, Unown, Rotom ve Tetramon paketleri gibi mekanikleri kapsar.
- Görevler bölümünde 261 ana hikâye, yan görev, ödül ilanı, etkinlik ve tesis kaydı. Başlangıç ve tamamlama adımları, bölge ve görev türü filtreleri.
- Heart Scale alma konumları, Sinnoh Underground giriş rotaları ve kazıdan çıkabilen 58 eşya.
- 268 güncel TM kaydı ve 0.938.0 arşivindeki 119 hareket. 0.988.0 rehber verisi, eski sürüm bilgileri sürüm filtresinde.
- Günlük yumurta farmı için sekiz duraklı kısa tur ve 30 NPC’yi kapsayan bölge rotaları.
- Ana ekrandan Driftveil’de 24 Unova BP, Johto’da 48 Frontier BP, PWT Triple kadrosu ve yumurta rotasına doğrudan erişim. Sık kullanılan kayıtlar **Kaydedilenler** bölümünde saklanır.
- TM, eşya ve NPC konumlarında bölge adları. Unova’nın Black 1 kayıtları ve Sevii Adaları ayrıca belirtilir.
- **Güncellemeler → Denetle ve güncelle** oyun sunucusunu kontrol eder ve varsa yeni rehber EXE’sini aynı tıklamayla indirip kurar. Rehber yeniden açılır. Kullanıcı ayarları ve Kaydedilenler korunur.
- **Güncellemeler → Son yama raporunu aç** 0068, 0069 ve 0070 yamalarının tam raporunu açar. Event Dungeon, Honey Tree, Altering Cave ve Sinnoh konumları içerik aramasında da bulunur.
- **Dungeon bildirimleri** açıkken rehber ön plandaki PokémonMMO penceresinin görünür sohbetini okur. Yeni Event Dungeon açılışını algılayınca Windows bildirimi gönderir ve son duyurudaki Dungeon Scout bölgesi ile rotasını gösterir. Aynı görünür duyuru yeniden bildirilmez. İlk taramada görünen duyurular geçmiş kabul edilir. Oyun ve rehber açıkken çalışır.
- **Dungeon Scout** kaydında standart giriş rotaları ve duyurulan New York saatini tarihine göre Türkiye saatine çeviren alan bulunur.
- Oyun başlatıcısı ve Markdown raporu aynı ekrandadır. Uygulama içi kurulum v1.4.0 ile geldi. Daha eski sürümlerden geçerken son EXE bir defa indirilir.

## Derleme

Windows ve .NET 10 SDK ile proje dizininde çalıştır:

    dotnet publish SahaRehberi.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish

Tek dosya 'publish/SahaRehberi.exe'. Kurulu oyunun yayın denetimi için uygulamadaki **Kurulum klasörü** düğmesiyle 'PokemonMMO.exe' başlatıcısının klasörünü seç.

Ekrandaki duyurular yerel Tesseract OCR ile okunur. Ekran görüntüleri kaydedilmez. OCR lisansları [Data/ocr/NOTICE.txt](Data/ocr/NOTICE.txt) dosyasında yer alır.

## Rehber ve sürüm bakımı

'Data/guide.json' kayıtları, yayın notlarını ve denetim referansını içerir. 'Data/egg-route.json' yumurta turlarını, 'Data/quests.json' görev adımlarını, 'Data/field-notes.json' Az Bilinenler kayıtlarını, 'Data/region-farm.json' bölgesel para ve av rotalarını içerir. Bir oyun sürümü incelendiğinde ilgili kayıtların sürümünü ve kaynak açıklamasını güncelle. 'baseline' manifest, etkin paket sırası ve takip edilen veri değerleri doğrulandıktan sonra değişir.

Uygulama sürümünü 'SahaRehberi.csproj' içindeki 'Version' alanından artır. Windows EXE iş akışı ana dala gönderilen değişiklikleri derler, paketlenmiş aramayı test eder ve EXE’yi iş akışı çıktısı olarak saklar. Proje sürümüyle eşleşen bir 'v' etiketi veya ana dalda 'release' girdisiyle başlatılan iş akışı EXE’yi GitHub Releases’a ekler.
