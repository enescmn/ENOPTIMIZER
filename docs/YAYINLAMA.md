# Yeni sürüm yayınlama

1. `Directory.Build.props` içindeki `<Version>` değerini artır. Hata düzeltmesi `1.0.1`, yeni özellik `1.1.0`, uyumsuz değişiklik `2.0.0`.
2. `CHANGELOG.md` dosyasının üstüne aynı sürümün bölümünü ekle (`## 1.0.1 - 2027-01-15`, altında `### TR` ve `### EN`).
3. Yerelde dene: `powershell -ExecutionPolicy Bypass -File build\release.ps1`. Çıktılar `release` klasörüne gelir.
4. Değişiklikleri gönder ve etiketi it:

```
git commit -am "ENOPTIMIZER 1.0.1"
git tag v1.0.1
git push origin main v1.0.1
```

Gerisini GitHub Actions yapar: derler, birim testlerini çalıştırır, kurulum EXE'sini, taşınabilir ZIP'i ve `checksum.txt` dosyasını üretir, köken belgesi (attestation) ekler, sürümü yayınlar ve siteyi yeniletir. Site sürüm, boyut, tarih ve SHA-256 değerlerini yayınlanan dosyalardan okur; elle değiştirilecek bağlantı yoktur.

## Bir kez yapılacaklar

| Nerede | Ad | Ne için |
|---|---|---|
| Netlify, Environment variables | `ADMIN_KEY` | Admin panelinin anahtarı. Uygulamada Ayarlar > Gelişmiş > Yönetici paneli bölümünden üretilir. En az 24 karakter. |
| Netlify, Build hooks → GitHub, Actions secrets | `NETLIFY_BUILD_HOOK` | Yeni sürümde siteyi otomatik yeniler. |
| GitHub, Actions secrets | `SIGN_PFX_BASE64`, `SIGN_PFX_PASSWORD` | Gerçek bir kod imzalama sertifikan olunca. Yoksa sürüm imzasız çıkar ve bunu söyler. |

Netlify sitesi bu depoya bağlı olmalıdır; ayarları `netlify.toml` içindedir. İlk site kurulumundan önce bir GitHub sürümü yayınlanmış olmalıdır, yoksa site derlemesi bilerek durur.

## Doğrulama

```
Get-FileHash .\ENOPTIMIZER-Setup-1.0.1.exe
gh attestation verify ENOPTIMIZER-Setup-1.0.1.exe --repo enescmn/ENOPTIMIZER
```

Depo adını ya da site adresini değiştirirsen `Directory.Build.props`, `installer/ENOPTIMIZER.iss`, `netlify.toml`, `site/release.json` ve `site/build.mjs` birlikte değişmelidir. Eski sürümler başka bir depodan güncelleme kabul etmez.
