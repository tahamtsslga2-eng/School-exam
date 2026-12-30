#!/usr/bin/env python3
"""تولید توضیحات انتشار دوزبانه (فارسی + انگلیسی) برای GitHub Release.
استفاده: release_notes.py <tag> <signed:boolean>"""

import sys

tag = sys.argv[1] if len(sys.argv) > 1 else "v1.0.0"
signed = (sys.argv[2] if len(sys.argv) > 2 else "false").lower() == "true"
version = tag.lstrip("v")

apk = f"SchoolExam-Android-{tag}.apk"
exe = f"SchoolExam-Windows-{tag}.exe"
setup = f"SchoolExam-Windows-Setup-{tag}.exe"

# تغییرات ویژهٔ هر نسخه — در توضیحات انتشار چاپ می‌شود
CHANGES = {
    "1.3.2": [
        "رفع کامل حلقهٔ «کد ۱ — پروسهٔ تونل به پایان رسید» در پنل ویندوز",
        "اعتبارسنجی کامل توکن تونل قبل از اجرا و هنگام ذخیره — توکن ناقص/مخدوش با پیام روشن فارسی رد می‌شود",
        "شروع مجدد خودکار تونل با تأخیر تصاعدی (۳ تا ۶۰ ثانیه) — دیگر لازم نیست «شروع تونل» دوباره زده شود",
        "پروتکل http2 (TCP) و نسخهٔ IP4 برای پایداری در شبکه‌های ایران + خاموش‌شدن به‌روزرسانی خودکار cloudflared",
        "گزارش کامل خطاها در فایل‌های روزانه + دکمهٔ «گزارش تونل» در تنظیمات",
        "ترمیم خودکار توکن مخدوش ذخیره‌شده از بستهٔ SchoolExam.Settings.json کنار EXE",
    ],
}

changes_fa = ""
changes_en = ""
if version in CHANGES:
    changes_fa = "\n### تغییرات این نسخه\n" + "\n".join(f"- {c}" for c in CHANGES[version]) + "\n"
    changes_en = "\n### Changes in this version\n" + "\n".join(f"- {c}" for c in CHANGES[version]) + "\n"

if signed:
    apk_note_fa = "- ✅ **امضای رسمی** با Keystore ارائه‌شده از GitHub Secrets."
    apk_note_en = "- ✅ **Properly signed** with the provided keystore (GitHub Secrets)."
else:
    apk_note_fa = ("- ⚠️ **وضعیت امضا: امضاشده با کلید توسعه (debug) و امضای رسمی نیست.** "
                   "قابل نصب برای تست است؛ برای انتشار رسمی در فروشگاه/موبایل‌دستیار، Keystore را در Secrets تعریف کنید.")
    apk_note_en = ("- ⚠️ **Signing status: signed with a development (debug) key — NOT a production signature.** "
                   "Installable for testing; define a keystore in Secrets for an official signed build.")

print(f"""# انتشار SchoolExamSystem {tag}

## فارسی

**فایل‌های این نسخه:**

| فایل | توضیح |
|---|---|
| `{apk}` | اپ دانش‌آموز اندروید (Release) |
| `{exe}` | سرور + پنل معلم ویندوز — تک‌فایل self-contained x64 |
| `{setup}` | نصب‌کننده ویندوز (Inno Setup) با Shortcut و Uninstall |
| `SHA256SUMS.txt` | جمع کنترلی SHA256 همه فایل‌ها |
{changes_fa}
### وضعیت امضای APK
{apk_note_fa}

### نصب سرور ویندوز (فعال‌سازی ابتدایی — سه قدم)
1. `{setup}` را دانلود، نصب و برنامه را اجرا کنید؛ سرور روی پورت ۵۰۰۰ بالا می‌آید.
2. تونل با تنظیمات پیش‌فرض خودکار شروع می‌شود (فایل SchoolExam.Settings.json داخل نصاب). اگر لازم شد، در «تنظیمات» کل فرمان کانکتور Cloudflare را در کادر توکن بچسبانید و «ذخیره» بزنید — سپس «شروع تونل». از این بعد اگر اتصال قطع شود خودکار وصل می‌شود.
3. ورود اولیه: کاربر `admin` رمز `admin1234` — **فوراً رمز را تغییر دهید.** آدرس عمومی (https) در تنظیمات نمایش داده می‌شود؛ دانش‌آموزان همان را استفاده می‌کنند.

### نصب اپ دانش‌آموز
1. `{apk}` را نصب کنید (اجازه منابع ناشناس).
2. دامنهٔ مدرسه از قبل داخل اپ جاسازی شده — گوشی لازم نیست به وای‌فای مدرسه وصل باشد؛ از هر جایی با اینترنت موبایل کار می‌کند.
3. دانش‌آموز فقط نام کاربری/رمز خودش را می‌زند (حساب‌ها از پنل معلم ساخته می‌شوند).

### شاخص‌های این نسخه
- سرور ASP.NET Core 10 + SignalR + JWT + SQLite با موتور مرکزی ExamSessionEngine
- تایمر آزمون قفل‌شده روی سرور؛ قطع اینترنت دانش‌آموز تایمر را متوقف نمی‌کند
- صف آفلاین با شناسه یکتای رویداد و همگام‌سازی بدون گزارش تکراری
- نظارت زنده با اشتراک صفحه مجاز اندروید (MediaProjection) + شبکه‌ای قابل بزرگ‌نمایی
- ثبت کامل رویدادها: ورود، دریافت برگه، خروج برنامه، قطع/وصل اینترنت، توقف اشتراک صفحه، ناهنجاری ساعت
- پنل ویندوز: داشبورد، کلاس‌ها، معلمان، آزمون‌ساز (تصویر/PDF)، نظارت زنده، گزارش، نمرات، تنظیمات، پشتیبان‌گیری
- تم روشن/تیره، فونت وزیرمتن، RTL کامل

---

## English

**Release assets:**

| File | Description |
|---|---|
| `{apk}` | Android student app (release build) |
| `{exe}` | Windows server + teacher panel — self-contained single-file x64 |
| `{setup}` | Windows installer (Inno Setup) with shortcuts and uninstaller |
| `SHA256SUMS.txt` | SHA256 checksums for all assets |
{changes_en}
### APK signing status
{apk_note_en}

### Windows server setup (beginner activation — three steps)
1. Download, install and run `{setup}`; the server listens on port 5000.
2. The tunnel starts automatically with the bundled preset (SchoolExam.Settings.json inside the installer). If needed, paste the full Cloudflare connector command into the token box in Settings, press Save, then Start Tunnel. Once started, it reconnects automatically after any drop.
3. Initial account: user `admin`, password `admin1234` — **change it immediately.** The public https address is shown in Settings; students use the same address.

### Student app
1. Install `{apk}` (allow unknown sources).
2. The school domain is embedded in the app — the phone does NOT need school Wi-Fi; it works from anywhere with mobile internet.
3. Students just enter their username/password (accounts are created by the teacher in the panel).

### Highlights
- ASP.NET Core 10 + SignalR + JWT + SQLite with a central ExamSessionEngine
- Server-authoritative exam timer; losing internet does not stop it
- Offline event queue with unique event IDs and duplicate-free resync
- Live monitoring via official Android MediaProjection screen sharing
- Full event audit: join, paper received, app exit, connectivity, screen share, clock anomaly
- Windows panel: dashboard, classes, teachers, exam builder (image/PDF), live monitor, reports, grades, settings, backups
- Light/Dark themes, Vazirmatn font, full RTL
""")
