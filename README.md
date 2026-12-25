# Win11 Post-Format Cleaner & System Control Suite (`v13.3.0`)

أداة أصلية متكاملة مبنية بلغة **C# + WPF-UI (.NET 8 Self-Contained Single-File EXE)** لتنظيف وضبط نظام **Windows 11 (24H2 / 25H2 / 26H2 & Insider)** بعد الفرمتة مباشرةً، بواجهة عربية عصرية (`Mica Dark & Light`) وأداء غير متزامن (`Async/Await`) مع قابلية تراجع كاملة `100%`.

- **تطوير:** **Mohamad Saad**
- **التواصل:** [maahmd@gmail.com](mailto:maahmd@gmail.com)

---

## طرق التثبيت والتشغيل

### 1. المثبّت الرسمي على ويندوز *(موصى به للجهاز الأساسي)*
نزّل **`Setup_Win11Cleaner.exe`** من صفحة [آخر إصدار (GitHub Releases)](https://github.com/maahmd/Win11_PostFormat_Cleaner_v13_CS/releases/latest) وثبّته كأي برنامج عادي:
- يثبّت البرنامج في مسار ثابت (`C:\Program Files\Win11Cleaner`) لضمان ثبات **التنظيف التلقائي المجدول**.
- يضيف اختصاراً في قائمة ابدأ وعلى سطح المكتب، ويظهر في **«التطبيقات المثبّتة»**.
- يحفظ الإعدادات والنسخ الاحتياطية والسجلات بأمان في **`C:\ProgramData\Win11Cleaner`** حتى لا تُمسح عند أي تحديث أو ترقية.
- عند إلغاء التثبيت، يحذف تلقائياً مهمة `Task Scheduler` ويُبقي نسخك الاحتياطية محفوظة.

### 2. النسخة المحمولة (`Portable`) أو التشغيل السريع بعد الفرمتة (One-Liner)
يمكنك تنزيل **`Win11Cleaner.exe`** مباشرةً (تعمل من أي مجلد أو فلاشة وتحفظ بياناتها بجانب الملف)، أو فتح **Windows PowerShell** كمسؤول (**Run as Administrator**) ولصق الأمر التالي:

```powershell
irm "https://raw.githubusercontent.com/maahmd/Win11_PostFormat_Cleaner_v13_CS/main/Install_Online.ps1" | iex
```

يقوم الأمر تلقائياً بجلب آخر إصدار رسمي من **GitHub Releases**، والتحقق من البصمة الأمنية **`SHA-256`**، وإزالة حظر SmartScreen (`Unblock-File`)، وتشغيل `Win11Cleaner.exe` على سطح المكتب دون الحاجة لتثبيت `.NET` مسبقاً.

---

## أبرز المميزات والأقسام الخمسة

### 1. إزالة Edge خارج أوروبا + أقفال الذكاء الاصطناعي وكاشف التراجع (`Drift Detection`)
- **حذف Microsoft Edge بالكامل خارج الاتحاد الأوروبي:** فك آمن لقفل المنطقة الجغرافية في `IntegratedServicesRegionPolicySet.json` مع حفظ نسخة احتياطية وإرجاع ملكية `TrustedInstaller`، وحذف `Edge Game Assist`، **مع حماية `WebView2 Runtime` بنسبة `100%`** حتى لا يتعطل أي برنامج يعتمد عليه.
- **أقفال الخصوصية والذكاء الاصطناعي (2026):** تعطيل وقفل `Windows Recall`، `Click to Do`، `Copilot & CopilotRuntime`، `Widgets`، و`OneDrive`، مع تحويل خدمة `WSAIFabricSvc` إلى الوضع اليدوي (`Manual`) وإنهاء `WorkloadsSessionHost` لتوفير `2–8 GB` من الرام الخامل.
- **كاشف تراجع لـ 12 بنداً:** يفحص فوراً أي قفل أعادت تحديثات ويندوز فتحه ويصلح المكسور فقط بضغطة زر.

### 2. الماسح الحي للتطبيقات (`AppX Scanner`) + مراقبة أسبوعية مزدوجة (`Winhance` + `Win11Debloat`)
- يفحص كل حزم `AppX` المثبّتة ويصنّفها بدقة إلى (**آمن** / **حذر** / **خطر** / **غير معروف**) مع تنبيه حماية عند محاولة تحديد أي مكوّن نظامي حرج.
- **تحديث هوائي تلقائي (`OTA`) لقاعدة التطبيقات:** يحدّث البرنامج ملف `Data/apps_db.json` تلقائياً عند التشغيل دون الحاجة لتنزيل `.exe` جديد.
- **بوت مراقبة أسبوعي ذكي على GitHub Actions:** يعمل تلقائياً **كل يوم جمعة الساعة 10:00 صباحاً بتوقيت دمشق (`Asia/Damascus`)** ليقارن مع كتالوجَي **`memstechtips/Winhance`** و**`Raphire/Win11Debloat`** مع استبعاد التطبيقات الموقوفة والملغاة تلقائياً وفصل الحزم الحساسة في تذكرة موحّدة دون تكرار.

### 3. التحكم بالنظام (`29` تعديلاً قابلاً للعكس بالكامل)
- **شاشات OLED وHDR والألعاب:** إيقاف `ACM` و`CABC` لحماية معايرة الألوان (`X-Rite`)، تفعيل `Auto HDR` وبث فيديو HDR، إيقاف `GameDVR` و`VBS/HVCI` لأقصى إطارات وأداء `VMware`، مع إبقاء `Xbox Game Bar` و`HAGS=2`.
- **طاقة اللابتوب والإقلاع والواجهة:** إلغاء تأخير بدء التشغيل (`0ms`)، القائمة الكلاسيكية المزدوجة (`26H2`)، تعطيل الشبكة أثناء السكون الحديث (`S0 Disconnected`)، إيقاف `Fast Startup` مع إبقاء السبات، وحماية تلقائية لمشتركي **Windows Insider** تمنع كسر تحديثات البيتا.

### 4. التنظيف العميق، التنظيف التلقائي المجدول، والتشخيص الحي للنظام
- بطاقات مراقبة فورية عبر `Win32 API` لاستهلاك الرام والعمليات وحالة `WSAIFabricSvc` والمساحة الحرة.
- تنظيف آمن للملفات المؤقتة وذاكرة تنزيل التحديثات و`Shader Cache` (`DirectX / NVIDIA / AMD`) و`WER` و`DNS`، مع خياري **`DISM StartComponentCleanup`** و**`SFC /scannow`**.
- **التنظيف التلقائي المجدول من داخل البرنامج:** اختر التكرار (**يومياً / أسبوعياً / شهرياً**) والوقت الدقيق، ليقوم البرنامج بإنشاء مهمة في **Windows Task Scheduler** (`\Win11Cleaner\ScheduledDeepClean`) تعمل بصمت بالخلفية بصلاحيات المسؤول بدون نافذة UAC، مع دعم التشغيل عند فتح الجهاز إذا فاته الموعد وخيار البطارية وحفظ سجل تاريخي في `Logs\ScheduledCleanup_History.txt`.
- حفظ تقرير مقارنة أداء تلقائي (**قبل ← بعد**) في مجلد `Logs`، وتوليد تقرير بطارية السكون المحلي `SleepStudy`، واختصارات وصول سريع لإدارة الأجهزة وبرامج بدء التشغيل.

### 5. البروفايل الموحّد، النسخ الاحتياطي الموسّع، والتحديث الذاتي العابر للأقراص
- **نسخ احتياطي تلقائي لـ 22 مفتاح ريجستري** مع سكربت استعادة فوري ونقطة استعادة للنظام، بالإضافة إلى ملف `Undo_All_Policies.reg`.
- **تحديث ذاتي متدفّق (`Streaming Self-Updater`):** شريط تقدّم حيّ (`MB` و`%`) وتحقق `SHA-256` مع سكربت استبدال `UTF-8 PowerShell` يعمل عبر الأقراص المختلفة (`C:` ↔ `D:` / USB) والمسارات العربية.
- **جسر `UniGetUI`:** زر فوري لفتح أو تثبيت `UniGetUI` لاستعادة حزم برامجك (`.ubundle`) بعد التنظيف.

---

## التشغيل الصامت عبر سطر الأوامر (CLI)

```powershell
# تطبيق البروفايل الكامل بصمت بعد الفرمتة
.\Win11Cleaner.exe --profile ".\Profiles\default_profile.json" --silent

# تشغيل التنظيف العميق للكاش فقط بصمت
.\Win11Cleaner.exe --deep-clean

# تشغيل التنظيف التلقائي المجدول بحسب الخيارات المحفوظة في Data\settings.json
.\Win11Cleaner.exe --scheduled-clean
```

---

## البناء المحلي من المصدر

يتطلب **.NET 8 SDK** على Windows:

```powershell
.\build_local.ps1
```

---

## المطوّر والحقوق

Developed & Maintained by **Mohamad Saad**  
Email: `maahmd@gmail.com`  
Repository: [github.com/maahmd/Win11_PostFormat_Cleaner_v13_CS](https://github.com/maahmd/Win11_PostFormat_Cleaner_v13_CS)
