# SekoVhid — sanal HID klavye + fare sürücüsü (KMDF + VHF)

Bu klasör SekoBot'un .NET uygulamasından bağımsızdır; CI onu derlemez ve `main`'e gönderilse bile
çalışan botlara dağıtılmaz.

```
driver/
├── inc/SekoVhidIoctl.h          sürücü ↔ istemci sözleşmesi (GUID, IOCTL kodları, yapılar)
├── SekoVhid/                    KMDF sürücüsü
│   ├── Driver.c                 DriverEntry, EvtDeviceAdd, VhfCreate/VhfStart, temizlik
│   ├── Queue.c                  IOCTL kuyruğu ve doğrulama
│   ├── Hid.c                    HID rapor tanımlayıcısı, rapor üretimi, VhfReadReportSubmit
│   ├── SekoVhid.h               ortak tanımlar, cihaz bağlamı
│   ├── SekoVhid.inf             kurulum (vhf.sys alt filtre olarak)
│   └── SekoVhid.vcxproj
├── client/SekoVhidClient.cpp    örnek C++ istemci (hareket, sol tık, "A" tuşu)
└── SekoVhid.sln
```

## Mimari

```
istemci --DeviceIoControl--> SekoVhid.sys --VhfReadReportSubmit--> vhf.sys --> HID sınıf sürücüsü
                                                                               ├─ kbdhid → klavye
                                                                               └─ mouhid → fare
```

`vhf.sys`, rapor tanımlayıcımızla bir alt HID cihazı oluşturur; Windows onu gerçek bir USB klavye/fare
gibi görür. mouclass/kbdclass'a kanca (hook) yok, gerçek cihazlara filtre yok.

## IOCTL arayüzü

| IOCTL | Girdi | Ne yapar |
|---|---|---|
| `IOCTL_SEKOVHID_MOUSE_MOVE` | `SEKOVHID_MOUSE_MOVE { LONG Dx, Dy }` | Göreceli hareket, ±32767 |
| `IOCTL_SEKOVHID_MOUSE_BUTTON` | `SEKOVHID_MOUSE_BUTTON { Buttons, Action }` | Sol/sağ/orta: bas, bırak, tıkla |
| `IOCTL_SEKOVHID_KEY` | `SEKOVHID_KEY { Usage, Action }` | Bir tuş: bas, bırak, bas-bırak |
| `IOCTL_SEKOVHID_RELEASE_ALL` | — | Basılı her şeyi bırakır |

`Usage` bir **HID kullanım kodudur** (sayfa 0x07), Windows sanal tuş kodu (VK_*) değildir:
`0x04`=A … `0x1D`=Z, `0x28`=Enter, `0x29`=Esc, `0x2C`=Boşluk, `0xE0..0xE7`=Ctrl/Shift/Alt/Win.

## Derleme

1. Visual Studio 2022 + "Desktop development with C++" + aynı sürümde **Windows SDK ve WDK** kurun.
2. `driver/SekoVhid.sln` açın, `Release | x64` seçip derleyin.
   Çıktı paketi: `SekoVhid/x64/Release/SekoVhid/` (`SekoVhid.sys`, `.inf`, `.cat`, test imzalı).

## Kurulum (test makinesi / sanal makine önerilir)

Windows, Microsoft imzası olmayan çekirdek sürücüsü yüklemez. Geliştirme için test imzası:

```bat
:: Yönetici komut istemi, sonra yeniden başlatın (Secure Boot açıksa önce kapatılmalı)
bcdedit /set testsigning on

:: WDK'daki devcon ile kök numaralandırılmış cihazı oluştur ve sürücüyü yükle
devcon install SekoVhid.inf Root\SekoVhid

:: Kaldırma
devcon remove Root\SekoVhid
pnputil /enum-drivers            :: SekoVhid'in oemNN.inf adını bulun
pnputil /delete-driver oemNN.inf /uninstall
```

Aygıt Yöneticisi'nde "SekoVhid Virtual HID Keyboard and Mouse" ve altında yeni bir HID klavye ve HID fare
görünmelidir. Sonra `SekoVhidClient.exe` yönetici olarak çalıştırılır.

## Güvenlik ve kararlılık notları

- **Erişim:** cihazı yalnızca SYSTEM ve Administrators açabilir (INF `Security` + `FILE_DEVICE_SECURE_OPEN`).
  Bu cihaza tutamaç (handle) açabilen biri, yönetici pencereleri dahil her yere yazabilir; normal
  kullanıcıya açmak bir yetki yükseltme açığı olur.
- **Tek istemci:** cihaz özeldir (exclusive). Tutamaç kapanınca — istemci çökse bile — sürücü basılı tüm
  tuş ve düğmeleri bırakır; "takılı kalan tuş" olmaz.
- **Bellek:** sürücü hiç havuz (pool) belleği ayırmaz; tüm durum KMDF cihaz bağlamındadır ve cihazla
  birlikte serbest bırakılır. Raporlar yığındadır; VHF tamponlu modda bunları kopyalar.
- **IRQL:** `DriverEntry`, `EvtDeviceAdd`, temizlik geri çağrıları PASSIVE_LEVEL'da ve sayfalanabilir;
  `VhfCreate`/`VhfStart`/`VhfDelete(Wait=TRUE)` yalnızca burada çağrılır. IOCTL yolu DISPATCH_LEVEL'a
  kadar çalışabilir: sayfalanmaz, bellek ayırmaz, sadece spin lock ve `VhfReadReportSubmit`
  (≤ DISPATCH_LEVEL) kullanır. Her istek tam olarak bir kez tamamlanır.
- Test için Driver Verifier önerilir: `verifier /standard /driver SekoVhid.sys`.
