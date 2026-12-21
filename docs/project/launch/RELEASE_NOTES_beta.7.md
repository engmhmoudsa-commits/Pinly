# Pinly v1.0.0-beta.7 · Public Beta

Pinly keeps selected Windows windows above others. This beta adds a redesigned Settings window with a live pin preview, improves the tray menu, and introduces an About page.

- Keyboard shortcuts are disabled in this beta, including combinations enabled in a previous build. Use the pin in the title bar or the tray menu.
- Update an existing beta.6 installation by opening the beta.7 MSI. The upgrade preserves settings and sign-in startup.
- Leave **Launch Pinly** selected on the final MSI screen to open Pinly Settings. Opening Pinly from Start brings up Settings. If a previous copy is running, Pinly switches to the installed copy without creating a duplicate.
- Use the Portable ZIP if you prefer to extract and run Pinly without MSI.
- Window identity and pin recovery checks were tightened. If no safe caption slot is available, use **Pin a window** in the tray for an eligible window.
- Windows 10 x64 was tested. Windows 11 has not been tested for this release. Requires .NET Framework 4.8 or later.
- This build is unsigned. A Windows reputation warning can appear. Compare each download with the supplied SHA-256 file.

| Download | File |
| --- | --- |
| Portable | [Pinly-1.0.0-beta.7-Portable-x64.zip](https://github.com/engmhmoudsa-commits/Pinly/releases/download/v1.0.0-beta.7/Pinly-1.0.0-beta.7-Portable-x64.zip) |
| Installer | [Pinly-1.0.0-beta.7-Setup-x64.msi](https://github.com/engmhmoudsa-commits/Pinly/releases/download/v1.0.0-beta.7/Pinly-1.0.0-beta.7-Setup-x64.msi) |
| Checksums | [SHA256SUMS.txt](https://github.com/engmhmoudsa-commits/Pinly/releases/download/v1.0.0-beta.7/SHA256SUMS.txt) |

## بالعربية

أُعيد تصميم الإعدادات مع معاينة مباشرة للدبوس، وتحسّنت قائمة الأيقونة بجوار الساعة وأُضيفت صفحة «حول Pinly». افتح مثبّت MSI الجديد للترقية من beta.6 مع حفظ الإعدادات وخيار بدء التشغيل، أو اختر الحزمة المحمولة للتشغيل بعد فك الضغط.

اختصارات لوحة المفاتيح مؤجلة، بما فيها الاختصارات المفعّلة سابقًا. للتثبيت استخدم الدبوس في شريط العنوان أو قائمة أيقونة Pinly.

تم الاختبار على Windows 10 x64. لم يُختبر Windows 11 في هذا الإصدار. الحزمة غير موقّعة وقد يظهر تنبيه سمعة Windows. بصمات الملفات موجودة في الجدول أعلاه.
يفتح خيار **Launch Pinly** في شاشة نهاية التثبيت نافذة الإعدادات مباشرة. يفتح Start الإعدادات ويمنع تشغيل نسخة ثانية. إذا كانت نسخة سابقة تعمل، يطلب Pinly إغلاقها قبل تشغيل النسخة المثبّتة.