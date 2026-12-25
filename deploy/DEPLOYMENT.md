# دليل النشر على الإنتاج — خزنة الوسيط العقاري (Ubuntu VPS + Nginx + .NET 10 + PostgreSQL + R2)

## 1. ملاحظة البيئة المحلية مقابل الإنتاج
- بيئة Google AI Studio الحالية تحتوي على Node.js/Vite فقط ولا تحتوي على `.NET 10 SDK` أو `PostgreSQL` مثبّتين محلياً.
- لذلك تم إنشاء **المشروع الكامل الفعلي لـ ASP.NET Core 10** داخل المجلد `/dotnet-app/`، مع تطبيق معاينة محلي تفاعلي بالواجهة العربية RTL على المنفذ `3000` للمعاينة البصرية.

## 2. خطوات النشر على خادم Ubuntu 24.04 LTS
1. **DNS & Cloudflare**:
   - وجّه سجل `A` لنطاق `app.example.com` إلى IP الخادم.
   - أنشئ حاوية R2 باسم `broker-vault-media` وخصص لها نطاقاً فرعياً عاماً مثل `images.example.com` أو اعتمد مسار `/media/public-watermarked/*` الوسيط.
   - أنشئ مفاتيح R2 بصلاحيات Object Read & Write للحاوية فقط.
2. **تأمين الخادم (Firewall)**:
   ```bash
   sudo ufw allow OpenSSH
   sudo ufw allow 'Nginx Full'
   sudo ufw enable
   ```
3. **تثبيت .NET 10 Runtime و PostgreSQL و Nginx**:
   ```bash
   sudo apt update && sudo apt install -y aspnetcore-runtime-10.0 postgresql nginx certbot python3-certbot-nginx
   ```
4. **تهيئة PostgreSQL و EF Core Migrations**:
   - أنشئ قاعدة بيانات `broker_vault` ومستخدم `broker_vault_app` بصلاحيات محدودة.
   - لا تفتح المنفذ `5432` للإنترنت.
   - طبّق الهجرات: `dotnet ef database update`
5. **تهيئة البيئة السرية**:
   - انسخ `/dotnet-app/.env.example` إلى `/etc/broker-vault/broker-vault.env` بملكية `root:www-data` وصلاحية `640`.
   - راجع ترخيص `SixLabors.ImageSharp` التجاري وأضف `ImageSharp__LicenseKey` عند اللزوم.
6. **تشغيل الخدمة و Nginx و HTTPS**:
   ```bash
   sudo cp deploy/systemd/broker-vault.service /etc/systemd/system/
   sudo systemctl enable --now broker-vault
   sudo cp deploy/nginx/broker-vault.conf /etc/nginx/sites-available/broker-vault
   sudo ln -s /etc/nginx/sites-available/broker-vault /etc/nginx/sites-enabled/
   sudo nginx -t && sudo systemctl reload nginx
   sudo certbot --nginx -d app.example.com
   ```
7. **النسخ الاحتياطي والمراقبة**:
   - أضف `deploy/scripts/backup-postgres.sh` إلى `crontab` يومياً، واختبره شهرياً عبر `deploy/scripts/verify-restore.sh`.
   - راقب صحة التطبيق عبر `GET /health`.
