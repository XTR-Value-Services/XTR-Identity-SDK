// Public-contract HTTP fixture. Synthetic credentials are never accepted by a real provider.
const http = require('node:http');
const organizationId = '22222222-2222-4222-8222-222222222222';
const calls = [];
http.createServer((request, response) => {
    const path = new URL(request.url, 'http://fixture.invalid').pathname;
    const reply = (status, value) => {
        response.writeHead(status, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
        response.end(JSON.stringify(value));
    };
    if (path === '/__requests') return reply(200, calls);
    calls.push({ method: request.method, path, organization: request.headers['mcs-organization-id'] || null,
        authenticated: request.headers.authorization === 'Bearer fixture-access' });
    if (!path.startsWith('/api/Integrations/v1/')) return reply(501, { code: 'not_modeled' });
    if (request.headers.authorization !== 'Bearer fixture-access') return reply(401, { code: 'invalid_token' });
    const operation = path.split('/').pop();
    if (operation === 'Me') return reply(200, { subject: '33333333-3333-4333-8333-333333333333',
        userId: '44444444-4444-4444-8444-444444444444', firstName: 'Fixture', lastName: 'User', displayName: 'Fixture User' });
    if (operation === 'Organizations') return reply(200, { items: [{ organizationId, organizationName: 'Fixture county' }], nextCursor: null });
    if (request.headers['mcs-organization-id'] !== organizationId) return reply(403, { code: 'organization_access_denied' });
    if (operation === 'Access') return reply(200, { organizationId, resource: 'authentication-api',
        allowedOperations: ['organization.read'], evaluatedAt: new Date().toISOString() });
    return reply(501, { code: 'not_modeled' });
}).listen(process.env.PORT || 4539);
