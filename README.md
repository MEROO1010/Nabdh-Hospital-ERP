<div align="center">

# نبض — Nabdh Hospital ERP

### نظام تشغيل مؤسسي للمستشفيات والعيادات · Hospital ERP in C# / ASP.NET Core

رحلة المريض كاملة في نظام واحد: تسجيل ومواعيد، تنويم وأسرّة فورية، صيدلية ومخزون أدوية،
مختبر مع تنبيهات حرجة، فوترة وتقسيم تأمين — بصلاحيات دقيقة لكل دور وسجل تدقيق كامل.

![.NET](https://img.shields.io/badge/.NET-10.0_LTS-512BD4?logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-ASP.NET_Core-239120?logo=csharp&logoColor=white)
![EF Core](https://img.shields.io/badge/EF_Core-SQLite-0D9488)
![SignalR](https://img.shields.io/badge/SignalR-Real--time_Bed_Board-2DD4BF)
![Tests](https://img.shields.io/badge/xUnit-28_tests-C9A227)
![CI](https://github.com/MEROO1010/nabdh-hospital-erp/actions/workflows/ci.yml/badge.svg)

> **مشروع بورتفوليو تعليمي — كل البيانات خيالية بالكامل** (المستشفى والمرضى والأطباء
> وشركات التأمين). لا يدّعي النظام أي امتثال تنظيمي صحي، ولا يُستخدم لأي قرار طبي حقيقي.

</div>

<!-- Screenshot placeholder: capture the landing page at http://localhost:5080 and save it as docs/landing.png, then uncomment the line below. -->
<!-- ![Nabdh landing page](docs/landing.png) -->

---

## لماذا هذا المشروع؟

أنظمة ERP العامة واسعة وسطحية، وتطبيقات حجز المواعيد مكررة. «نبض» ERP **متخصص لقطاع واحد**
(الصحة)، فيثبت قواعد عمل عميقة بدل شاشات إدخال كثيرة: تنافس على سرير ودواء، حسابات تأمين،
صلاحيات طبية حساسة، وتدقيق لكل وصول لملف مريض.

## الوحدات

| الوحدة | ماذا تفعل | قاعدة العمل الأهم |
|---|---|---|
| **المرضى والمواعيد** | تسجيل بملف طبي، حجز وإلغاء مواعيد، زيارات بتشخيص وعلامات حيوية | لا موعدان متداخلان لنفس الطبيب (`409`) |
| **التنويم والأسرّة** | دخول / نقل / خروج، لوحة أسرّة فورية بـ SignalR، نسبة إشغال لكل قسم | لا مريضان على سرير واحد ولا تنويم مزدوج — في الكود وقاعدة البيانات |
| **الصيدلية** | أدوية ودفعات بتواريخ انتهاء، تنبيهات نقص وقرب انتهاء | صرف الوصفة بترتيب FEFO بعد فحصها كاملة، فلا صرف جزئي |
| **المختبر** | كتالوج فحوصات بمديات مرجعية، طلبات ونتائج | النتيجة الحرجة تنبّه الطبيب الطالب فوراً |
| **الفوترة والتأمين** | فواتير متعددة البنود ومطالبات بحالات انتقال | تحمّل المريض أولاً، ثم نسبة التغطية، بحد السقف السنوي المتبقي |
| **الصلاحيات والتدقيق** | 6 أدوار بسياسات JWT دقيقة | كل وصول لملف مريض يُسجَّل: مَن ومتى وماذا |
| **التقارير** | إشغال، إيرادات حسب القسم وبين التأمين والمرضى، طلبات معلّقة | مجمّعة من بيانات التشغيل نفسها |

## المعمارية — Clean Architecture

```mermaid
flowchart LR
    subgraph Api["Nabdh.Api — HTTP layer"]
        C[Controllers<br/>thin: routing + policies]
        H[SignalR BedBoardHub]
        L[Arabic RTL landing page]
    end
    subgraph App["Nabdh.Application — use cases"]
        S[Services<br/>appointments · admissions · pharmacy<br/>lab · billing · reports · audit]
        I[IAppDbContext · ITokenService · IPasswordHasher]
    end
    subgraph Infra["Nabdh.Infrastructure — implementations"]
        EF[EF Core AppDbContext<br/>+ partial unique indexes]
        JWT[JWT issuing · PBKDF2 hashing]
        SEED[Fictional seed data]
    end
    subgraph Dom["Nabdh.Domain — zero dependencies"]
        E[Entities + enums]
        R[Pure rules: insurance split<br/>claim transitions · permission matrix]
    end
    C --> S
    H -.->|BedBoardChanged| C
    S --> I
    S --> R
    EF -. implements .-> I
    JWT -. implements .-> I
    App --> Dom
    Infra --> App
    Api --> Infra
```

**45 REST endpoint** + فحص صحة `/health` + SignalR hub على `/hubs/bed-board` + صفحة هبوط عربية على `/`.
توثيق Swagger تفاعلي على `/swagger` بعناوين ووسوم لكل وحدة وزر Authorize للتوكن.

## نموذج البيانات — ERD (مختصر)

```mermaid
erDiagram
    DEPARTMENT ||--o{ DOCTOR : has
    DEPARTMENT ||--o{ BED : has
    PATIENT ||--o{ APPOINTMENT : books
    DOCTOR ||--o{ APPOINTMENT : sees
    PATIENT ||--o{ VISIT : has
    PATIENT ||--o| ADMISSION : "active stay"
    BED ||--o| ADMISSION : "active stay"
    ADMISSION ||--o{ ADMISSION_TRANSFER : moves
    PATIENT ||--o{ PRESCRIPTION : receives
    PRESCRIPTION ||--|{ PRESCRIPTION_ITEM : contains
    MEDICATION ||--o{ MEDICATION_BATCH : stocked_as
    MEDICATION ||--o{ PRESCRIPTION_ITEM : prescribed
    PATIENT ||--o{ LAB_ORDER : tested
    LAB_TEST ||--o{ LAB_ORDER : ordered
    LAB_ORDER ||--o| LAB_RESULT : produces
    INSURANCE_PLAN ||--o{ PATIENT : covers
    PATIENT ||--o{ INVOICE : billed
    INVOICE ||--|{ INVOICE_ITEM : contains
    INVOICE ||--o| CLAIM : claimed
    USER ||--o{ AUDIT_LOG : acts
```

## قواعد العمل المُختبَرة

| # | القاعدة | أين تُفرض |
|---|---|---|
| 1 | لا موعدان متداخلان لنفس الطبيب | `AppointmentService` → `409` |
| 2 | لا سرير لمريضين ولا تنويم مزدوج لمريض | `AdmissionService` + فهارس فريدة جزئية في قاعدة البيانات |
| 3 | خروج المريض يحرّر السرير فوراً ويغلق مدة التنويم | `AdmissionService.DischargeAsync` |
| 4 | صرف الوصفة FEFO (الأقرب انتهاءً أولاً) ورفض عند نقص المخزون دون أي خصم | `PharmacyService.DispenseAsync` |
| 5 | تقسيم التأمين: تحمّل، ثم نسبة تغطية، بحد السقف السنوي المتبقي | `InsuranceCalculator` (دالة نقية) |
| 6 | نتيجة مختبر حرجة تولّد تنبيهاً للطبيب الطالب | `LabService.EnterResultAsync` |
| 7 | كل دور يصل فقط لما تسمح به سياساته | مصفوفة `Permissions` في Domain تبني سياسات الـ API |
| 8 | لا حذف فعلي للسجلات الطبية والمالية | إلغاء بحالة وسبب (موعد، مطالبة) |
| 9 | انتقالات حالات المطالبة مقيدة بمسار قانوني | `ClaimTransitions` → انتقال غير قانوني `409` |
| 10 | كل وصول لملف مريض يُسجَّل في التدقيق | `PatientService` + `AuditService` |

**28 حالة اختبار xUnit** تغطي هذه القواعد على قاعدة SQLite حقيقية داخل الذاكرة:
تعارض مواعيد، تنويم مزدوج، تحرير سرير، ترتيب FEFO، رفض نقص مخزون، 5 حالات لحساب التأمين،
انتقال مطالبة غير قانوني، تنبيه نتيجة حرجة، حدود صلاحيات الأدوار، تجزئة كلمات المرور، وسجل التدقيق.

## حسابات التجربة

| الدور | البريد | كلمة المرور | أبرز الصلاحيات |
|---|---|---|---|
| Admin | `admin@nabdh.demo` | `Admin@123` | كل شيء + سجل التدقيق |
| Reception | `reception@nabdh.demo` | `Reception@123` | مرضى، مواعيد، تنويم، فوترة |
| Doctor | `doctor@nabdh.demo` | `Doctor@123` | زيارات، وصفات، طلبات مختبر |
| Nurse | `nurse@nabdh.demo` | `Nurse@123` | متابعة المنوّمين |
| Pharmacist | `pharmacist@nabdh.demo` | `Pharma@123` | صرف وصفات ومخزون |
| Lab | `lab@nabdh.demo` | `Lab@123` | إدخال نتائج المختبر |

> كلمات مرور تجريبية لبيانات خيالية فقط. مفتاح توقيع JWT في `appsettings.json` مفتاح تجريبي
> موثّق كذلك — يُستبدل ويُحفظ في متغيرات بيئة/مخزن أسرار قبل أي نشر حقيقي.

## التشغيل

### محلياً (أمر واحد)

المتطلب: [.NET 10 SDK](https://dotnet.microsoft.com/download) فقط — قاعدة البيانات SQLite
تُنشأ وتُزرع ببيانات خيالية تلقائياً عند أول تشغيل، دون أي إعداد خارجي.

```bash
dotnet run --project src/Nabdh.Api
```

ثم افتح:

- **صفحة الهبوط العربية:** http://localhost:5080
- **توثيق Swagger:** http://localhost:5080/swagger
- **فحص الصحة:** http://localhost:5080/health

### على GitHub Codespaces من الآيباد

1. افتح الـ repo في Codespaces (فيه `.devcontainer` يجهّز .NET 10 ويرمّم المنفذ 5080 تلقائياً).
2. افتح تبويب **الطرفية** في الأسفل، و**اضغط داخل الطرفية نفسها أولاً** حتى يصل اللصق إليها
   لا إلى محرر الملفات، ثم الصق الأمر واضغط Enter:

   ```bash
   dotnet run --project src/Nabdh.Api
   ```

3. افتح تبويب **المنافذ**، وابحث عن المنفذ **5080**، واضغط أيقونة فتحه في المتصفح.
   (إن لم يظهر، أضفه يدوياً من «إضافة منفذ» واكتب 5080.)
4. اترك الطرفية تعمل أثناء التصفح؛ إيقافها يوقف النظام.

### الاختبارات

```bash
dotnet test Nabdh.sln
```

### Docker

```bash
docker compose up --build
# ثم http://localhost:5080
```

## جرّب سيناريو كامل في Swagger

1. `POST /api/auth/login` بحساب الاستقبال ← انسخ التوكن واضغط **Authorize** في Swagger.
2. `GET /api/beds/board` — شوف لوحة الأسرّة وحالة كل سرير.
3. `POST /api/admissions` — نوّم مريضاً على سرير متاح، ثم جرّب تنويم مريض آخر على نفس السرير: `409`.
4. بدّل لحساب الطبيب: أنشئ وصفة `POST /api/prescriptions` وطلب مختبر `POST /api/lab/orders`.
5. بحساب الصيدلي: `POST /api/prescriptions/{id}/dispense` — يُخصم من أقرب دفعة انتهاءً (FEFO).
6. بحساب المختبر: أدخل نتيجة حرجة (مثلاً بوتاسيوم `6.8`) ثم بحساب الطبيب شوف `GET /api/notifications`.
7. بحساب الاستقبال: أنشئ فاتورة `POST /api/invoices` ولاحظ تقسيم التأمين/المريض تلقائياً،
   ثم أنشئ مطالبة وحرّك حالاتها — وجرّب انتقالاً غير قانوني لترى `409`.
8. بحساب المدير: `GET /api/audit-logs` و`GET /api/reports/summary`.

## تبديل مزوّد قاعدة البيانات — PostgreSQL / SQL Server

الافتراضي SQLite لسهولة التشغيل. للتبديل: أضف حزمة
`Npgsql.EntityFrameworkCore.PostgreSQL` أو `Microsoft.EntityFrameworkCore.SqlServer` لمشروع
Infrastructure، واستبدل `UseSqlite` بـ `UseNpgsql` / `UseSqlServer` في `Program.cs`،
وغيّر سلسلة الاتصال في `appsettings.json`. بقية الكود لا تتغير لأن الخدمات تعتمد على `IAppDbContext`.

## حدود المشروع وخارطة الطريق

**مقصود في هذه النسخة:** API كامل بصفحة هبوط، دون واجهة تشغيل ويب كاملة؛
JWT دون Refresh Token؛ تنبيهات داخل النظام دون SMS/واتساب؛ تأمين تجريبي دون تكامل فعلي؛
فرع مستشفى واحد؛ عتبات مختبر تجريبية للتنبيه فقط، لا منطق قرار طبي.

**لاحقاً:** واجهة Blazor/React للتشغيل اليومي، تطبيق مريض Flutter، Refresh Token،
تعدد فروع، جدولة مناوبات، وتقارير أعمق.

## هيكل المشروع

```
nabdh-hospital-erp/
├── src/
│   ├── Nabdh.Domain/          # كيانات + قواعد نقية (بلا أي اعتماديات)
│   ├── Nabdh.Application/     # خدمات حالات الاستخدام + DTOs + واجهات
│   ├── Nabdh.Infrastructure/  # EF Core + JWT + PBKDF2 + بيانات خيالية
│   └── Nabdh.Api/             # Controllers + SignalR + Swagger + صفحة الهبوط
├── tests/Nabdh.Tests/         # 28 حالة اختبار xUnit لقواعد العمل
├── .github/workflows/ci.yml   # بناء + اختبارات عند كل دفع
├── .devcontainer/             # تجهيز Codespaces (.NET 10 + منفذ 5080)
├── Dockerfile / docker-compose.yml
└── Nabdh.sln
```

## وصف ووسوم الـ repo (جاهزة للنسخ)

**Description:**
`Hospital ERP API in C# / ASP.NET Core — admissions & bed management, pharmacy inventory, lab orders, billing & insurance split, role-based access and audit log. Fictional demo data.`

**Topics:**
`csharp` · `aspnet-core` · `dotnet` · `ef-core` · `clean-architecture` ·
`hospital-management` · `erp` · `healthcare` · `signalr` · `docker`

---

<div align="center">

بُني بواسطة **مروة السقاف** — مهندسة برمجيات · جدة
Frontend · Flutter · UI/UX · Data Analysis · Backend (Laravel & .NET)

</div>
