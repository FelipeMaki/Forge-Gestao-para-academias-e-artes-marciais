import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, api, toQuery } from './api';

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(body === null ? null : JSON.stringify(body), {
    status,
    headers: { 'content-type': 'application/json' },
  });
}

describe('api client', () => {
  const fetchMock = vi.fn<typeof fetch>();

  beforeEach(() => {
    fetchMock.mockReset();
    vi.stubGlobal('fetch', fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('sends GET requests with credentials and no CSRF token', async () => {
    document.cookie = 'forge_csrf=existing-token; path=/';
    fetchMock.mockResolvedValueOnce(jsonResponse({ ok: true }));

    const result = await api<{ ok: boolean }>('/api/students');

    expect(result).toEqual({ ok: true });
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe('/api/students');
    expect(init?.method).toBe('GET');
    expect(init?.credentials).toBe('include');
    const headers = init?.headers as Headers;
    expect(headers.get('Accept')).toBe('application/json');
    expect(headers.get('X-CSRF-Token')).toBeNull();
    expect(init?.body).toBeUndefined();
  });

  it('fetches the CSRF cookie before mutating requests and sends JSON', async () => {
    fetchMock
      .mockImplementationOnce(async () => {
        document.cookie = 'forge_csrf=fetched-token; path=/';
        return jsonResponse({ ok: true });
      })
      .mockResolvedValueOnce(jsonResponse({ id: 'student-1' }, 201));

    const created = await api<{ id: string }>('/api/students', {
      method: 'post',
      body: { fullName: 'Ana Silva' },
    });

    expect(created).toEqual({ id: 'student-1' });
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls[0][0]).toBe('/api/auth/csrf');

    const [url, init] = fetchMock.mock.calls[1];
    expect(url).toBe('/api/students');
    expect(init?.method).toBe('POST');
    expect(init?.body).toBe(JSON.stringify({ fullName: 'Ana Silva' }));
    const headers = init?.headers as Headers;
    expect(headers.get('X-CSRF-Token')).toBe('fetched-token');
    expect(headers.get('Content-Type')).toBe('application/json');
  });

  it('reuses an existing CSRF cookie without calling the csrf endpoint', async () => {
    document.cookie = 'forge_csrf=read-token; path=/';
    fetchMock.mockResolvedValueOnce(jsonResponse({ ok: true }));

    await api('/api/students/1', { method: 'DELETE' });

    expect(fetchMock).toHaveBeenCalledTimes(1);
    const headers = fetchMock.mock.calls[0][1]?.headers as Headers;
    expect(headers.get('X-CSRF-Token')).toBe('read-token');
  });

  it('returns undefined for 204 responses', async () => {
    document.cookie = 'forge_csrf=token; path=/';
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));
    await expect(api('/api/students/1', { method: 'DELETE' })).resolves.toBeUndefined();
  });

  it('throws ApiError with the server message and validation errors', async () => {
    document.cookie = 'forge_csrf=token; path=/';
    fetchMock.mockResolvedValueOnce(
      jsonResponse({ message: 'Dados inválidos.', errors: { fullName: ['Informe o nome.'] } }, 400),
    );

    const error = await api('/api/students', { method: 'POST', body: {} }).catch((err: unknown) => err);

    expect(error).toBeInstanceOf(ApiError);
    const apiError = error as ApiError;
    expect(apiError.status).toBe(400);
    expect(apiError.message).toBe('Dados inválidos.');
    expect(apiError.errors).toEqual({ fullName: ['Informe o nome.'] });
  });

  it('uses a friendly default message for forbidden responses without a body message', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({}, 403));
    await expect(api('/api/settings/gym')).rejects.toMatchObject({
      status: 403,
      message: 'Você não tem permissão para realizar esta ação.',
    });
  });

  it('dispatches forge:unauthorized on 401 for regular endpoints', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ message: 'Sessão expirada.' }, 401));
    const listener = vi.fn();
    window.addEventListener('forge:unauthorized', listener);

    await expect(api('/api/students')).rejects.toMatchObject({ status: 401, message: 'Sessão expirada.' });

    window.removeEventListener('forge:unauthorized', listener);
    expect(listener).toHaveBeenCalledTimes(1);
  });

  it('does not dispatch forge:unauthorized when skipped or for auth endpoints', async () => {
    document.cookie = 'forge_csrf=token; path=/';
    const listener = vi.fn();
    window.addEventListener('forge:unauthorized', listener);

    fetchMock.mockResolvedValueOnce(jsonResponse({ message: 'Sessão expirada.' }, 401));
    await expect(api('/api/students', { skipUnauthorizedEvent: true })).rejects.toBeInstanceOf(ApiError);

    fetchMock.mockResolvedValueOnce(jsonResponse({ message: 'Credenciais inválidas.' }, 401));
    await expect(api('/api/auth/login', { method: 'POST', body: {} })).rejects.toMatchObject({
      status: 401,
      message: 'Credenciais inválidas.',
    });

    window.removeEventListener('forge:unauthorized', listener);
    expect(listener).not.toHaveBeenCalled();
  });

  it('exposes the error code and dispatches forge:password-change-required on 403 password_change_required', async () => {
    document.cookie = 'forge_csrf=token; path=/';
    fetchMock.mockResolvedValueOnce(
      jsonResponse(
        { code: 'password_change_required', message: 'Você precisa alterar a senha inicial antes de continuar.' },
        403,
      ),
    );
    const listener = vi.fn();
    window.addEventListener('forge:password-change-required', listener);

    const error = await api('/api/students', { method: 'POST', body: {} }).catch((err: unknown) => err);

    window.removeEventListener('forge:password-change-required', listener);
    expect(error).toBeInstanceOf(ApiError);
    const apiError = error as ApiError;
    expect(apiError.status).toBe(403);
    expect(apiError.code).toBe('password_change_required');
    expect(apiError.message).toBe('Você precisa alterar a senha inicial antes de continuar.');
    expect(listener).toHaveBeenCalledTimes(1);
  });

  it('does not dispatch forge:password-change-required for other forbidden responses', async () => {
    document.cookie = 'forge_csrf=token; path=/';
    fetchMock.mockResolvedValueOnce(jsonResponse({ code: 'forbidden', message: 'Sem permissão.' }, 403));
    const listener = vi.fn();
    window.addEventListener('forge:password-change-required', listener);

    const error = await api('/api/students', { method: 'POST', body: {} }).catch((err: unknown) => err);

    window.removeEventListener('forge:password-change-required', listener);
    expect((error as ApiError).code).toBe('forbidden');
    expect(listener).not.toHaveBeenCalled();
  });

  it('wraps network failures in an ApiError with status 0', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'));
    const error = await api('/api/students').catch((err: unknown) => err);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(0);
    expect((error as ApiError).message).toContain('Não foi possível conectar ao servidor');
  });

  it('builds query strings skipping empty values', () => {
    expect(toQuery({ page: 1, search: '', status: null, active: true, modalityId: undefined })).toBe(
      '?page=1&active=true',
    );
    expect(toQuery({})).toBe('');
  });
});
