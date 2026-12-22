export class ApiError extends Error {
  status: number;
  errors?: Record<string, string[]>;
  code?: string;

  constructor(message: string, status: number, errors?: Record<string, string[]>, code?: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.errors = errors;
    this.code = code;
  }
}

function readCookie(name: string): string | null {
  const prefix = `${name}=`;
  const parts = document.cookie.split(';');
  for (const part of parts) {
    const trimmed = part.trim();
    if (trimmed.startsWith(prefix)) {
      return decodeURIComponent(trimmed.slice(prefix.length));
    }
  }
  return null;
}

let csrfRequest: Promise<string | null> | null = null;

async function getCsrfToken(): Promise<string | null> {
  const existing = readCookie('forge_csrf');
  if (existing) {
    return existing;
  }

  if (!csrfRequest) {
    csrfRequest = fetch('/api/auth/csrf', { credentials: 'include' })
      .then(() => readCookie('forge_csrf'))
      .finally(() => {
        csrfRequest = null;
      });
  }

  return csrfRequest;
}

type ApiOptions = Omit<RequestInit, 'body'> & {
  body?: unknown;
  skipUnauthorizedEvent?: boolean;
};

export async function api<T>(path: string, options: ApiOptions = {}): Promise<T> {
  const method = (options.method ?? 'GET').toUpperCase();
  const headers = new Headers(options.headers);
  headers.set('Accept', 'application/json');

  const mutating = !['GET', 'HEAD', 'OPTIONS'].includes(method);
  let body: BodyInit | undefined;

  if (options.body !== undefined && options.body !== null) {
    if (options.body instanceof FormData) {
      body = options.body;
    } else {
      headers.set('Content-Type', 'application/json');
      body = JSON.stringify(options.body);
    }
  }

  if (mutating) {
    const token = await getCsrfToken();
    if (token) {
      headers.set('X-CSRF-Token', token);
    }
  }

  let response: Response;
  try {
    response = await fetch(path, {
      ...options,
      method,
      headers,
      body,
      credentials: 'include',
    });
  } catch {
    throw new ApiError('Não foi possível conectar ao servidor. Verifique sua conexão e tente novamente.', 0);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  const contentType = response.headers.get('content-type') ?? '';
  const payload = contentType.includes('application/json') ? await response.json().catch(() => null) : await response.text();

  if (!response.ok) {
    const data = payload as { message?: string; errors?: Record<string, string[]>; code?: string } | null;
    const message =
      (typeof data === 'object' && data?.message) ||
      (response.status === 403 ? 'Você não tem permissão para realizar esta ação.' : 'Ocorreu um erro ao processar sua solicitação.');
    const code = typeof data === 'object' && data?.code ? data.code : undefined;
    if (response.status === 401 && !options.skipUnauthorizedEvent && !path.startsWith('/api/auth/')) {
      window.dispatchEvent(new Event('forge:unauthorized'));
    }
    if (response.status === 403 && code === 'password_change_required' && !path.startsWith('/api/auth/')) {
      window.dispatchEvent(new Event('forge:password-change-required'));
    }
    throw new ApiError(message, response.status, data?.errors, code);
  }

  return payload as T;
}

export function toQuery(params: Record<string, string | number | boolean | null | undefined>): string {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== null && value !== undefined && value !== '') {
      search.set(key, String(value));
    }
  }
  const query = search.toString();
  return query ? `?${query}` : '';
}
