# Deployment and go-live checklist

This guide takes one Linux server from nothing to a running HTTPS deployment. It then walks through a manual check of every module.
It uses `deploy/docker-compose.yml` with the production overrides in `deploy/docker-compose.prod.yml`. The rest of
the operations detail (settings, health checks, logs, restore) is in [operations.md](operations.md).

Time needed: about 1 hour to deploy, then 3 to 4 hours for the full manual check.

## Part 1: Deploy

### 1. Get a server and a domain

- A Linux VM (Ubuntu 24.04 LTS recommended) with **2 vCPU, 4 GB RAM, 40 GB SSD** to start. For more than about 20
  active tenants or heavy reporting, use 4 vCPU and 8 GB.
- Any provider works: AWS Lightsail or EC2 (Mumbai region), DigitalOcean (Bangalore), Azure or Hetzner.
- A domain or subdomain you control, for example `billing.yourcompany.com`.
- An SMTP account for e-mail, for example Amazon SES, SendGrid, Zoho Mail or Google Workspace SMTP relay.

### 2. Point DNS at the server

Create an **A record** for your domain with the server's public IP. Wait until `nslookup billing.yourcompany.com`
returns that IP. Caddy needs this before it can get the HTTPS certificate.

### 3. Prepare the server

SSH in, then:

```bash
sudo apt update && sudo apt -y upgrade
# Firewall: only SSH and web traffic.
sudo ufw allow OpenSSH && sudo ufw allow 80/tcp && sudo ufw allow 443/tcp && sudo ufw --force enable
# Docker and the compose plugin.
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker $USER   # log out and back in after this
docker compose version          # must be v2.24 or newer
```

### 4. Get the code

The repository is private, so use a read-only deploy key. Run `ssh-keygen -t ed25519` on the server, then add the public key under GitHub repo → Settings
→ Deploy keys.

```bash
git clone git@github.com:urwithmubin/billingsystem.git /opt/billing
cd /opt/billing
git checkout main
```

### 5. Create the production settings

```bash
cp .env.production.example .env.production
openssl rand -base64 48   # run three times: POSTGRES_PASSWORD, JWT_SIGNING_KEY, DATA_KEY
nano .env.production
chmod 600 .env.production
```

Fill in every value:

| Setting | What to put |
| --- | --- |
| `DOMAIN` | `billing.yourcompany.com` (no https://) |
| `EXTRA_SITE_ADDRESSES` | Optional. Other addresses to serve, space-separated, for example a LAN IP `192.168.1.103` |
| `POSTGRES_PASSWORD`, `JWT_SIGNING_KEY`, `DATA_KEY` | Three different random strings from `openssl`. **Store them in your password manager.** Never change `DATA_KEY` after users turn on two-step sign-in. |
| `PLATFORM_ADMIN_EMAIL`, `PLATFORM_ADMIN_PASSWORD` | Your super-admin login (organization code `PLATFORM`). Use a strong password. |
| `EMAIL_FROM_NAME` | The sender name on e-mails from the app: `Profit`. A server set up earlier may still say `Billing Platform` here; change it there. |
| `EMAIL_FROM`, `SMTP_*` | From your mail provider. The From address must be allowed by the provider (verified domain or sender). |
| `SIGNUP_ENABLED` | `false` if only you create tenants; `true` to let companies start a free trial themselves. |

### 6. Start everything

```bash
cd /opt/billing/deploy
docker compose -f docker-compose.yml -f docker-compose.prod.yml --env-file ../.env.production up -d --build
docker compose -f docker-compose.yml -f docker-compose.prod.yml --env-file ../.env.production ps
```

The first build takes 5 to 10 minutes. Every service should show `running`, and `api` should show `healthy`.

Save yourself typing with an alias:

```bash
echo "alias dc='docker compose -f /opt/billing/deploy/docker-compose.yml -f /opt/billing/deploy/docker-compose.prod.yml --env-file /opt/billing/.env.production'" >> ~/.bashrc && source ~/.bashrc
```

### 7. Check it is healthy

```bash
dc exec api curl -fsS http://localhost:8080/health/ready   # "status": "Healthy", with database, storage and jobs
dc logs api --tail 50                                      # no errors; "Applied migration" lines on first start
dc logs caddy --tail 20                                    # "certificate obtained successfully"
```

Open `https://billing.yourcompany.com`. You should see the sign-in page with a valid padlock.

### 8. First sign-in

1. Sign in with organization code `PLATFORM` and your platform admin e-mail and password.
2. Go to **Platform → Plans** and check the plan prices and limits. Edit them to match your pricing.
3. Go to **Platform → Tenants**, create your first real tenant (or test the trial sign-up, below), and sign in as its
   admin in a private browser window.

### 9. Backups off the server

The `backup` service writes a nightly dump and file archive to `/opt/billing/deploy/backups` at 01:30 IST. Copy them
off the server, because a backup on the same disk does not survive losing the server. For example, with
[rclone](https://rclone.org) to S3, Backblaze B2 or Google Drive:

```bash
sudo apt -y install rclone && rclone config   # create a remote called "offsite"
crontab -e
# add: 0 3 * * * rclone copy /opt/billing/deploy/backups offsite:billing-backups --max-age 48h
```

Take one backup now and check that it appears:

```bash
dc run --rm --entrypoint sh backup /scripts/backup.sh && ls -lh /opt/billing/deploy/backups
```

### 10. Updating later

```bash
cd /opt/billing && git pull
dc run --rm --entrypoint sh backup /scripts/backup.sh     # backup first
dc up -d --build                                          # migrations apply on start
dc exec api curl -fsS http://localhost:8080/health/ready
```

To roll back, restore the backup taken before the update and check out the previous version. The steps are in
[operations.md](operations.md#restore).

## Part 2: Manual check

Work through this once on the new server, signed in as a tenant admin unless a step says otherwise. Tick each item.
Use a test tenant (for example code `UAT`) and delete or suspend it afterwards from Platform → Tenants.

### A. Sign-up, sign-in and security

- [ ] **Trial sign-up** (if enabled): on the sign-in page click *Start a free trial*, fill the form, and receive the
      confirmation e-mail. The link creates the workspace, and you can sign in. The platform admin also gets an e-mail.
- [ ] **Forgot password**: the reset e-mail arrives, the link works, and the old password stops working.
- [ ] **Lockout**: five wrong passwords lock the account for 15 minutes.
- [ ] **Two-step sign-in**: under your name → Account, turn it on with an authenticator app, sign out, and sign in
      with the code.
- [ ] **Users and roles**: create a role with only *View* on masters and a user with that role. As that user, the
      *New* buttons are hidden and direct URLs show *no permission*.
- [ ] **Company access**: limit a user to one company. They do not see the other company's documents.
- [ ] **Audit trail** (Setup → Audit trail): your changes appear with user, time and before/after values.
- [ ] **Tenant isolation**: with two tenants, data created in one is never visible in the other. Check customers,
      invoices and reports.

### B. Setup

- [ ] **Companies & branches**: company details, GSTIN, address, invoice footer, a branch, and the financial year
      2026-27.
- [ ] **Numbering**: change the invoice pattern (for example `INV/{FY}/{SEQ:5}`) and check the next invoice uses it.
- [ ] **Approval levels**: invoices over ₹1,00,000 need approval by a role. Check that it triggers.
- [ ] **Message log**: every e-mail from these tests shows as *Sent* (not *Failed*).
- [ ] **Subscription & usage**: the plan, limits and usage counts look right.

### C. Masters

- [ ] Create one of each by hand: UOM, tax category (GST 18% = CGST 9 + SGST 9 and IGST 18), TDS deduction,
      customer, vendor (with a document expiry), material type, subtype, brand, material, service, project and cost centre.
- [ ] **Import**: on Customers, click *Import*, download the Excel template, fill 5 rows with one mistake, and upload.
      The mistake is reported by row, and nothing is saved. Fix it, upload again, and press *Import 5*. Upload the same
      file again: all 5 are skipped.
- [ ] Repeat the import for vendors, materials, services, projects and employees.

### D. Store

- [ ] **Opening stock**: Store → Transactions → *Import opening stock*. Upload balances for two stores, then open each
      draft and post it.
- [ ] **Stock on hand** shows the quantities and values; the **Stock ledger** shows the opening entries.
- [ ] **Receipt** from a vendor, **Issue** to a project, **Transfer** between stores, and **Return** from a project:
      each posts, and stock on hand changes correctly.
- [ ] **Issue more than available**: refused (unless the store allows negative stock).
- [ ] **Adjustment and stock count**: these need approval. Approve as another user and check the balance.
- [ ] **Reorder level**: an item below its level appears on the dashboard and in notifications.

### E. Sales

- [ ] **PO / work order** for a customer with a value limit.
- [ ] **Invoice** against it: a same-state customer gets CGST + SGST, and an other-state customer gets IGST. TDS
      deducts if set on the customer. Submit, approve if needed, then post. The number is assigned on posting.
- [ ] **Print / PDF** the invoice. Check the company details, GSTIN, tax split, amount in words and footer.
- [ ] Invoicing beyond the PO value is blocked or warned. The PO-expiry reminder appears when it is near its end.
- [ ] **Receipt**: record a part payment against the invoice. The status changes to *Partially paid*, and
      **Receivables / ageing** shows the balance in the right bucket.
- [ ] **Credit note** against the invoice: it posts and reduces the outstanding amount.
- [ ] **Recurring invoice**: set it monthly, starting today. A draft is created within 30 minutes.
- [ ] **Cancel** a posted invoice with a reason. It drops out of totals, and the audit trail records the reason.

### F. Expenses and people

- [ ] **Employees** with cost rates; **Project allocations**; **Timesheets** for a week.
- [ ] **Travel request**, then an **Advance**: approve it and pay it.
- [ ] **Expense claim** against the advance: submit, approve and settle. The advance balance is correct.
- [ ] **Vendor bill** with GST and TDS: approve it and record the payment.
- [ ] **Reimbursement**: approve it and pay it.
- [ ] **Approval delegation**: delegate your approvals to another user for today. They can approve, and the history
      shows *on behalf of*.
- [ ] **Escalation**: an approval left pending past its time escalates and e-mails the escalation user.

### G. Reports and accounting

- [ ] **Dashboard**: the tiles (outstanding, overdue, billed this month, received, spent, awaiting payment, low stock),
      the trend and the top projects all match what you entered.
- [ ] **Project finance**: revenue, material, employee and expense cost, profit and margin per project.
      **Project employee cost** matches the timesheets × rates.
- [ ] **Registers** (invoice, receipt, expense), **Statements** (customer, vendor), **Tax summary** and
      **Travel & claims**: open each, filter by date, and export to Excel and CSV.
- [ ] **Saved views**: save a filter set, reopen it, and share it with the team.
- [ ] **Scheduled reports**: schedule a register daily to your e-mail. It arrives with the attachment.
- [ ] **Accounting**: set up **Ledger mapping**, then create a **Voucher export** for the month. Each voucher
      balances (debits = credits), and the file downloads.
- [ ] **Notifications** (bell): approvals waiting, overdue invoices, expiring vendor documents and low stock.

### H. Platform admin

- [ ] As a tenant admin, ask to upgrade (Subscription & usage → *Ask for…*). As the platform admin, approve it under
      Tenants. The tenant's plan changes, and both sides get the e-mail.
- [ ] A tenant past its plan's end date becomes read-only. Renewing restores it.

### I. Operations

- [ ] `dc exec api curl -fsS http://localhost:8080/health/ready` is Healthy.
- [ ] The next morning, a new dump is in `deploy/backups` and in the off-site copy.
- [ ] **Restore drill**: on a spare VM, restore last night's backup ([operations.md](operations.md#restore)) and sign in.
      Do this once before go-live, then quarterly.
- [ ] Optional load test against a staging copy (never production): see
      [operations.md](operations.md#performance-checks).

### J. Before real customers

- [ ] Delete or suspend the test tenant.
- [ ] Platform admin password stored safely, and two-step sign-in turned on for the platform admin.
- [ ] `.env.production` backed up in your password manager. Without `DATA_KEY` and `JWT_SIGNING_KEY`, a restore elsewhere
      needs everyone to reset their two-step sign-in.
- [ ] Uptime monitor (for example UptimeRobot) on `https://billing.yourcompany.com`.
