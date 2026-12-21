<p align="center"><img src="assets/Pinly.svg" width="72" height="72" alt=""></p>
<h1 align="center">Pinly</h1>
<p align="center"><strong>ثبّت نافذتك فوق غيرها بضغطة واحدة.</strong></p>
<p align="center">
  <a href="https://github.com/engmhmoudsa-commits/Pinly/releases/download/v1.0.0-beta.7/Pinly-1.0.0-beta.7-Portable-x64.zip"><strong>تحميل النسخة المحمولة</strong></a>
  · <a href="https://github.com/engmhmoudsa-commits/Pinly/releases/download/v1.0.0-beta.7/Pinly-1.0.0-beta.7-Setup-x64.msi">مثبّت MSI</a>
  · <a href="README.md">English</a>
</p>
<p align="center">الإصدار العام beta.7 · غير موقّع · Windows x64</p>

![صفحة الإعدادات العامة لـPinly بالمظهر الداكن](site/assets/settings-ar-dark.png)

**للترقية من beta.6** افتح مثبّت MSI لـbeta.7. يحدّث النسخة المثبّتة ويحفظ إعداداتك وخيار بدء التشغيل.

## بدء الاستخدام

1. فك ضغط الحزمة وشغّل `Pinly.exe`. تظهر الأيقونة بجوار الساعة.
2. اضغط الدبوس بجوار أزرار النافذة لتبقى فوق غيرها. اضغط الدبوس مرة أخرى لفك التثبيت.
3. إذا غاب الدبوس عن نافذة مؤهلة، اختر **تثبيت نافذة** من قائمة الأيقونة.

يدعم Pinly تثبيت أكثر من نافذة كل واحدة على حدة. من الإعدادات يمكنك تغيير اللغة والمظهر والاستثناءات والتشغيل عند تسجيل الدخول.

## التوافق والخصوصية

| الجانب | الحالة |
| --- | --- |
| Windows 10 1809 أو أحدث، x64 | النظام المستهدف. جرى الاختبار على Windows 10 22H2. |
| Windows 11 x64 | لم يُختبر في هذا الإصدار. |
| .NET Framework | الإصدار 4.8 أو أحدث. |
| موضع الدبوس | يتحقق Pinly من مساحة آمنة في شريط العنوان. القائمة متاحة للنوافذ المؤهلة إذا غاب الدبوس. |

يعمل Pinly دون اتصال. يقرأ معلومات النوافذ محليًا لوضع الدبوس وعرض عناصر القائمة. تُحفظ الإعدادات وحالة الاستعادة في `%LOCALAPPDATA%/Pinly/State`. قد يعرض Windows تنبيه سمعة للإصدار التجريبي غير الموقّع. تقدر تقارن بصمة SHA-256 بالملف المرفق مع التنزيلات.

## الترخيص

Pinly مجاني للاستخدام الشخصي والمؤسسي الداخلي، ومصدره متاح للاطلاع والدراسة. يجوز للأفراد تعديله للاستخدام الشخصي الخاص وفق الترخيص. التحميل الرسمي من GitHub Releases وموقع Pinly فقط. إدارة المشروع `engmhmoudsa-commits`.

[الترخيص](LICENSE_AR.md) · [النص الإنجليزي](LICENSE) · [إشعارات الطرف الثالث](THIRD_PARTY_NOTICES.md) · [الموقع الرسمي](https://engmhmoudsa-commits.github.io/Pinly/)

[مصفوفة التوافق](docs/project/PINLY_COMPATIBILITY_MATRIX.md) · [القيود المعروفة](docs/LIMITATIONS.md) · [ملفات الإصدار والبصمات](https://github.com/engmhmoudsa-commits/Pinly/releases/tag/v1.0.0-beta.7)

## البناء والمساهمة

جهّز PowerShell 7 وVisual Studio Build Tools مع Roslyn. يحدد ملف `VERSION` رقم البناء. استخدم `PINLY_CSC` إذا احتجت تحديد مسار المترجم.

```powershell
pwsh -NoProfile -File .\scripts\Build.ps1 -Tests
& .\.build\Pinly.Tests.exe
pwsh -NoProfile -File .\tests\Test-Packages.ps1
```

نفّذ اختبارات الواجهة في سطح مكتب معزول. تجد الحزم في `Release`. خيار `-SkipInstaller` يبني دون مثبّت.

[المساهمة](CONTRIBUTING.md) · [الإبلاغ الأمني](SECURITY.md) · [سجل التغييرات](CHANGELOG.md) · [بنية المحرك](docs/ARCHITECTURE.md)
