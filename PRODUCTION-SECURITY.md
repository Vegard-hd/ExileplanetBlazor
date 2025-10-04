# Security Best Practices for Production Deployment

## ✅ Implemented Security Measures

### 1. **Forwarded Headers Configuration**

- Properly handles `X-Forwarded-For` and `X-Forwarded-Proto` from reverse proxy
- Ensures correct client IP and HTTPS detection behind proxy

### 2. **Security Headers**

- `X-Content-Type-Options: nosniff` - Prevents MIME sniffing
- `X-Frame-Options: SAMEORIGIN` - Prevents clickjacking
- `X-XSS-Protection: 1; mode=block` - Legacy XSS protection
- `Referrer-Policy: strict-origin-when-cross-origin` - Controls referrer info
- `Permissions-Policy` - Restricts browser features (camera, mic, geolocation)
- `Content-Security-Policy` - Restricts resource loading (XSS protection)

### 3. **HSTS (HTTP Strict Transport Security)**

- Forces HTTPS for 1 year
- Includes subdomains
- Preload enabled for browser HSTS lists

### 4. **Container Security**

- Non-root user (`appuser`) runs the application
- Minimal attack surface
- Production environment explicitly set

### 5. **Logging**

- Reduced verbosity in production (Warning level)
- Prevents sensitive data leakage in logs

## 🔧 Additional Reverse Proxy Configuration

### Nginx Example (`/etc/nginx/sites-available/exileplanet.com`)

```nginx
# Rate limiting
limit_req_zone $binary_remote_addr zone=general:10m rate=10r/s;
limit_req_zone $binary_remote_addr zone=api:10m rate=30r/s;

# Upstream to Blazor container
upstream blazor_backend {
    server 127.0.0.1:8080;
    keepalive 32;
}

server {
    listen 443 ssl http2;
    server_name exileplanet.com www.exileplanet.com;

    # SSL Configuration (Let's Encrypt)
    ssl_certificate /etc/letsencrypt/live/exileplanet.com/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/exileplanet.com/privkey.pem;
    ssl_protocols TLSv1.2 TLSv1.3;
    ssl_ciphers HIGH:!aNULL:!MD5;
    ssl_prefer_server_ciphers on;
    ssl_session_cache shared:SSL:10m;
    ssl_session_timeout 10m;

    # Security headers (additional to app-level)
    add_header Strict-Transport-Security "max-age=31536000; includeSubDomains; preload" always;

    # Rate limiting
    limit_req zone=general burst=20 nodelay;

    # Blazor WebSocket support
    location /_blazor {
        proxy_pass http://blazor_backend;
        proxy_http_version 1.1;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection "upgrade";
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_cache_bypass $http_upgrade;

        # WebSocket timeout
        proxy_read_timeout 3600s;
        proxy_send_timeout 3600s;
    }

    # Main application
    location / {
        proxy_pass http://blazor_backend;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Real-IP $remote_addr;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header Connection keep-alive;

        # Timeouts
        proxy_connect_timeout 60s;
        proxy_send_timeout 60s;
        proxy_read_timeout 60s;
    }

    # Static file caching
    location ~* \.(jpg|jpeg|png|gif|ico|css|js|svg|woff|woff2|ttf|eot)$ {
        proxy_pass http://blazor_backend;
        proxy_cache_valid 200 7d;
        add_header Cache-Control "public, max-age=604800, immutable";
    }

    # Security: Block common attack patterns
    location ~* \.(env|git|svn|htaccess|htpasswd)$ {
        deny all;
        return 404;
    }

    # Sitemap
    location = /sitemap.xml {
        proxy_pass http://blazor_backend;
        proxy_cache_valid 200 1d;
    }
}

# HTTP to HTTPS redirect
server {
    listen 80;
    server_name exileplanet.com www.exileplanet.com;
    return 301 https://$server_name$request_uri;
}
```

### Traefik Example (docker-compose.yml labels)

```yaml
services:
  exileplanet:
    image: exileplanet-blazor:latest
    labels:
      - "traefik.enable=true"
      - "traefik.http.routers.exileplanet.rule=Host(`exileplanet.com`) || Host(`www.exileplanet.com`)"
      - "traefik.http.routers.exileplanet.entrypoints=websecure"
      - "traefik.http.routers.exileplanet.tls.certresolver=letsencrypt"
      - "traefik.http.services.exileplanet.loadbalancer.server.port=8080"

      # Rate limiting
      - "traefik.http.middlewares.exileplanet-ratelimit.ratelimit.average=100"
      - "traefik.http.middlewares.exileplanet-ratelimit.ratelimit.burst=50"

      # Security headers (Traefik adds these)
      - "traefik.http.middlewares.exileplanet-headers.headers.stsSeconds=31536000"
      - "traefik.http.middlewares.exileplanet-headers.headers.stsIncludeSubdomains=true"
      - "traefik.http.middlewares.exileplanet-headers.headers.stsPreload=true"

      # Apply middlewares
      - "traefik.http.routers.exileplanet.middlewares=exileplanet-ratelimit,exileplanet-headers"
```

## 🚀 Deployment Checklist

### Before Launch:

- [ ] Set `ASPNETCORE_ENVIRONMENT=Production` in container/environment
- [ ] Configure `AllowedHosts` in `appsettings.Production.json`
- [ ] Set Directus `StaticToken` via environment variable (not in appsettings!)
- [ ] Enable HTTPS in reverse proxy with valid SSL certificate
- [ ] Configure rate limiting in reverse proxy
- [ ] Test WebSocket connectivity for Blazor Server
- [ ] Set up monitoring/logging (e.g., Serilog, Application Insights)
- [ ] Configure backup strategy for Directus database
- [ ] Test contact form submission in production
- [ ] Verify meta tags render correctly for SEO
- [ ] Run security scan (e.g., OWASP ZAP, Nikto)

### Environment Variables:

```bash
# In your container runtime or docker-compose
ASPNETCORE_ENVIRONMENT=Production
Directus__StaticToken=your_secure_token_here
ASPNETCORE_URLS=http://+:8080
```

### Docker Compose Example:

```yaml
version: "3.8"
services:
  exileplanet:
    image: exileplanet-blazor:latest
    container_name: exileplanet
    restart: unless-stopped
    environment:
      - ASPNETCORE_ENVIRONMENT=Production
      - Directus__StaticToken=${DIRECTUS_TOKEN}
    ports:
      - "127.0.0.1:8080:8080"
    networks:
      - web
    security_opt:
      - no-new-privileges:true
    cap_drop:
      - ALL
    read_only: false

networks:
  web:
    external: true
```

## 🔒 Additional Security Recommendations

1. **API Token Security**: Never commit `Directus.StaticToken` to git. Use environment variables or secrets management.

2. **Database Access**: Ensure Directus database is not publicly accessible.

3. **Monitoring**: Set up uptime monitoring (e.g., UptimeRobot, Pingdom).

4. **Backups**: Automate daily backups of Directus database and assets.

5. **Updates**: Keep .NET runtime and base images updated for security patches.

6. **DDoS Protection**: Consider Cloudflare or similar CDN for additional protection.

7. **Web Application Firewall (WAF)**: Enable if using Cloudflare or similar service.

8. **Regular Security Audits**: Run automated security scans monthly.

## 📊 Performance Optimization

1. **Enable Response Compression** in Program.cs:

   ```csharp
   builder.Services.AddResponseCompression(options =>
   {
       options.EnableForHttps = true;
   });
   ```

2. **Configure Caching** in reverse proxy for static assets.

3. **Use CDN** for images from Directus CMS.

4. **Enable HTTP/2** in reverse proxy.

## 🆘 Troubleshooting

### WebSockets not working:

- Verify `Upgrade` and `Connection` headers are forwarded
- Check firewall allows WebSocket traffic
- Increase proxy timeouts for long-lived connections

### HTTPS redirect loop:

- Ensure `X-Forwarded-Proto` header is set correctly
- Verify `UseForwardedHeaders()` is called before `UseHttpsRedirection()`

### Rate limiting too aggressive:

- Adjust burst values in reverse proxy
- Whitelist your monitoring service IPs
