'use strict';

import * as https from 'https';

// The NuGet v3 endpoints the explorer reads. The search endpoint lists packages by a query; the flat container lists
// every version of one package, which is the complete list the version picker needs.
const SearchEndpoint = 'https://azuresearch-usnc.nuget.org/query';
const FlatContainer = 'https://api.nuget.org/v3-flatcontainer';

export interface PackageSummary {
  id: string;
  version: string;
  description: string;
  totalDownloads: number;
}

// GETs a JSON document and resolves with it. A response that is not 200 fails the call.
function getJson<T>(url: string): Promise<T> {
  return new Promise((resolve, reject) => {
    https.get(url, { headers: { 'User-Agent': 'Socordia-VSCode' } }, response => {
      if (response.statusCode !== 200) {
        response.resume();
        reject(new Error(`NuGet answered ${response.statusCode} for ${url}`));
        return;
      }
      let body = '';
      response.setEncoding('utf8');
      response.on('data', chunk => body += chunk);
      response.on('end', () => {
        try {
          resolve(JSON.parse(body) as T);
        } catch (error) {
          reject(error);
        }
      });
    }).on('error', reject);
  });
}

// Packages matching a query, with their latest version.
export async function searchPackages(query: string, prerelease: boolean): Promise<PackageSummary[]> {
  const url = `${SearchEndpoint}?q=${encodeURIComponent(query)}&take=30&prerelease=${prerelease}`;
  const result = await getJson<{ data: { id: string; version: string; description?: string; totalDownloads?: number }[] }>(url);
  return result.data.map(item => ({
    id: item.id,
    version: item.version,
    description: item.description ?? '',
    totalDownloads: item.totalDownloads ?? 0,
  }));
}

// Every version of a package, newest first. Prerelease versions are left out unless asked for.
export async function versionsOf(id: string, prerelease: boolean): Promise<string[]> {
  const lower = id.toLowerCase();
  const result = await getJson<{ versions: string[] }>(`${FlatContainer}/${lower}/index.json`);
  return result.versions
    .filter(version => prerelease || !version.includes('-'))
    .sort(compareVersions)
    .reverse();
}

// The newest stable version of a package, or null when it has none.
export async function latestStableOf(id: string): Promise<string | null> {
  const versions = await versionsOf(id, false);
  return versions[0] ?? null;
}

// Compares two versions by their numeric parts, so 10.0.1 is newer than 9.0.0. A prerelease suffix is ignored here,
// because the callers only compare stable versions.
export function compareVersions(left: string, right: string): number {
  const parts = (version: string) => version.split('-')[0].split('.').map(part => parseInt(part, 10) || 0);
  const a = parts(left);
  const b = parts(right);
  for (let index = 0; index < Math.max(a.length, b.length); index++) {
    const difference = (a[index] ?? 0) - (b[index] ?? 0);
    if (difference !== 0) {
      return difference;
    }
  }
  return 0;
}
