دعم كامل لاختيار اللغة العربية أو الإنجليزية في المثبّت الرسمي وداخل البرنامج بشكل فوري بدون إعادة تشغيل، مع إصلاح تحميل Arabic.isl في Inno Setup.

## اختر طريقة التنزيل المناسبة لك | Download Options
| الملف | مناسب لـ | الوصف |
|---|---|---|
| **`Setup_Win11Cleaner.exe`** | جهازك الأساسي *(موصى به / Recommended)* | مثبّت رسمي ثنائي اللغة (**العربية / English**) يثبّت البرنامج في `Program Files\Win11Cleaner` ويمرّر لغة التثبيت للبرنامج تلقائياً عند أول تشغيل. |
| **`Win11Cleaner.exe`** | الفلاشة أو بعد الفرمتة مباشرة | نسخة محمولة (`Portable`) ثنائية اللغة تعمل فوراً بدون تثبيت مع زر تبديل فوري بين العربية والإنجليزية. |

## أبرز الجديد في الإصدار v13.4.0
- **مثبّت رسمي ثنائي اللغة (العربية + English):**
  - إصلاح مسار اكتشاف `ISCC.exe` في `build-release.yml` و`build_local.ps1` بحيث يفحص `C:\Program Files (x86)\Inno Setup 6\ISCC.exe` قبل Chocolatey shim لضمان تضمين ملف **`Languages\Arabic.isl`** الرسمي فعلياً.
  - تفعيل نافذة اختيار اللغة عند بدء التثبيت (`ShowLanguageDialog=yes`).
  - تمرير اللغة التي اختارها المستخدم في المثبّت عبر `installer_lang.txt` إلى البرنامج في أول تشغيل (إذا لم يكن هناك `settings.json` مسبق).
- **تبديل لغوي فوري داخل البرنامج (Zero-Restart Arabic / English):**
  - زر تبديل مباشر (**`English` / `العربية`**) في القائمة الجانبية بجانب زر المظهر يبدّل القواميس (`Localization/Strings.ar.xaml` و`Strings.en.xaml`) واتجاه الواجهة (`RTL ↔ LTR`) فوراً بدون إعادة تشغيل، ويحفظ الاختيار في `Data\settings.json`.
  - ترجمة كاملة لـ **116 تطبيقاً** في `Data/apps_db.json` (`FriendlyEn` / `NoteEn`)، و**29 تعديلاً** للنظام، و**12 بنداً** في كاشف التراجع (`Drift`)، وتفاصيل **التنظيف التلقائي المجدول**، ورسائل **التحديث الذاتي** وتقرير المقارنة.

## التثبيت السريع للنسخة المحمولة (PowerShell كمسؤول)
```powershell
irm "https://raw.githubusercontent.com/maahmd/Win11_PostFormat_Cleaner_v13_CS/main/Install_Online.ps1" | iex
```

---
تطوير: **Mohamad Saad** — `maahmd@gmail.com`
