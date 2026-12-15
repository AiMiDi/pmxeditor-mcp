import { DomainSpec, OperationSpec, OperationTag, ParamSpec, ValidationIssue, ValidationResult } from "./types.js";
import { coreDomains } from "./domains/core.js";
import { visualDomains } from "./domains/visual.js";
import { geometryDomains } from "./domains/geometry.js";
import { riggingDomains } from "./domains/rigging.js";
import { physicsDomains } from "./domains/physics.js";
import { queryDomains } from "./domains/query.js";

export const ALL_DOMAINS: DomainSpec[] = [
  ...coreDomains.slice(0, 4), // meta, file, model, ui
  ...visualDomains,           // view, camera, selection, transform
  coreDomains[4],             // plugin
  ...queryDomains,            // query
  ...geometryDomains,         // vertex, face, material
  ...riggingDomains,          // bone, morph, display
  ...physicsDomains,          // body, joint, softbody
];

export class OperationCatalog {
  private readonly domainMap = new Map<string, DomainSpec>();
  private readonly opMap = new Map<string, OperationSpec>();

  constructor(domains: DomainSpec[] = ALL_DOMAINS) {
    for (const d of domains) {
      this.domainMap.set(d.name, d);
      for (const opSpec of d.operations) {
        const key = `${opSpec.domain}.${opSpec.action}`;
        this.opMap.set(key, opSpec);
      }
    }
  }

  get domainCount(): number {
    return this.domainMap.size;
  }

  get operationCount(): number {
    return this.opMap.size;
  }

  listDomains(): Array<{ domain: string; count: number; description: string }> {
    return Array.from(this.domainMap.values()).map((d) => ({
      domain: d.name,
      count: d.operations.length,
      description: d.description,
    }));
  }

  getDomain(domain: string): DomainSpec | undefined {
    return this.domainMap.get(domain.toLowerCase());
  }

  getOperation(fullName: string): OperationSpec | undefined {
    return this.opMap.get(fullName.trim().toLowerCase());
  }

  listOperations(options?: {
    domain?: string;
    search?: string;
    tag?: OperationTag | string;
  }): Array<{ operation: string; summary: string; tags: OperationTag[] }> {
    const domainFilter = options?.domain?.trim().toLowerCase();
    const searchFilter = options?.search?.trim().toLowerCase();
    const tagFilter = options?.tag?.trim().toLowerCase();

    const results: Array<{ operation: string; summary: string; tags: OperationTag[] }> = [];
    for (const [fullName, spec] of this.opMap.entries()) {
      if (domainFilter && spec.domain !== domainFilter) continue;
      if (tagFilter && !spec.tags.includes(tagFilter as OperationTag)) continue;
      if (searchFilter) {
        const haystack = [
          fullName,
          spec.summary,
          ...spec.tags,
          ...Object.keys(spec.params),
          ...Object.values(spec.params).map((p) => p.description),
        ]
          .join(" ")
          .toLowerCase();
        if (!haystack.includes(searchFilter)) continue;
      }
      results.push({
        operation: fullName,
        summary: spec.summary,
        tags: spec.tags,
      });
    }
    return results;
  }

  getHelp(operations: string[]): {
    operations: Array<{
      operation: string;
      summary: string;
      tags: OperationTag[];
      params: Record<string, ParamSpec>;
      example?: Record<string, unknown>;
    }>;
    unknown: string[];
  } {
    const found: Array<{
      operation: string;
      summary: string;
      tags: OperationTag[];
      params: Record<string, ParamSpec>;
      example?: Record<string, unknown>;
    }> = [];
    const unknown: string[] = [];

    for (const raw of operations) {
      const name = raw.trim().toLowerCase();
      const spec = this.opMap.get(name);
      if (!spec) {
        unknown.push(raw);
      } else {
        found.push({
          operation: `${spec.domain}.${spec.action}`,
          summary: spec.summary,
          tags: spec.tags,
          params: spec.params,
          ...(spec.example ? { example: spec.example } : {}),
        });
      }
    }
    return { operations: found, unknown };
  }

  validateParams(fullName: string, rawParams: Record<string, unknown> = {}): ValidationResult {
    const spec = this.getOperation(fullName);
    if (!spec) {
      return {
        valid: false,
        params: rawParams,
        errors: [{ param: "operation", message: `Unknown operation '${fullName}'. Use pe_catalog to list valid operations.` }],
      };
    }

    const errors: ValidationIssue[] = [];
    const resolved: Record<string, unknown> = { ...rawParams };

    for (const [key, paramSpec] of Object.entries(spec.params)) {
      const val = resolved[key];
      if (val === undefined || val === null) {
        if (paramSpec.required) {
          errors.push({ param: key, message: `Missing required parameter '${key}' (${paramSpec.type})` });
        } else if (paramSpec.default !== undefined && !(key in resolved)) {
          // Leave undefined unless caller needs defaults; keep payload lean unless default is explicitly needed
        }
        continue;
      }

      const typeErr = validateParamType(key, val, paramSpec);
      if (typeErr) {
        errors.push({ param: key, message: typeErr });
      }
    }

    return {
      valid: errors.length === 0,
      params: resolved,
      errors,
    };
  }
}

function isVec(val: unknown, len: number): boolean {
  if (Array.isArray(val) && val.length === len && val.every((n) => typeof n === "number" && Number.isFinite(n))) {
    return true;
  }
  if (val !== null && typeof val === "object" && !Array.isArray(val)) {
    const o = val as Record<string, unknown>;
    if (len === 2) return typeof o.x === "number" && typeof o.y === "number";
    if (len === 3) {
      return (
        (typeof o.x === "number" && typeof o.y === "number" && typeof o.z === "number") ||
        (typeof o.r === "number" && typeof o.g === "number" && typeof o.b === "number")
      );
    }
    if (len === 4) {
      return (
        (typeof o.x === "number" && typeof o.y === "number" && typeof o.z === "number" && typeof o.w === "number") ||
        (typeof o.r === "number" && typeof o.g === "number" && typeof o.b === "number" && typeof o.a === "number")
      );
    }
  }
  return false;
}

function validateParamType(key: string, val: unknown, spec: ParamSpec): string | null {
  switch (spec.type) {
    case "string":
      if (typeof val !== "string") return `Parameter '${key}' must be a string`;
      break;
    case "number":
      if (typeof val !== "number" || !Number.isFinite(val)) return `Parameter '${key}' must be a finite number`;
      break;
    case "integer":
      if (typeof val !== "number" || !Number.isInteger(val)) return `Parameter '${key}' must be an integer`;
      break;
    case "boolean":
      if (typeof val !== "boolean") return `Parameter '${key}' must be a boolean`;
      break;
    case "array":
      if (!Array.isArray(val)) return `Parameter '${key}' must be an array`;
      break;
    case "object":
      if (val === null || typeof val !== "object" || Array.isArray(val)) return `Parameter '${key}' must be an object`;
      break;
    case "vec2":
      if (!isVec(val, 2)) return `Parameter '${key}' must be a 2-number array [x,y] or {x,y}`;
      break;
    case "vec3":
      if (!isVec(val, 3)) return `Parameter '${key}' must be a 3-number array [x,y,z] or {x,y,z}/{r,g,b}`;
      break;
    case "vec4":
      if (!isVec(val, 4)) return `Parameter '${key}' must be a 4-number array [x,y,z,w] or {x,y,z,w}/{r,g,b,a}`;
      break;
    case "indexOrName":
      if (typeof val !== "string" && !(typeof val === "number" && Number.isInteger(val))) {
        return `Parameter '${key}' must be an integer index or string name`;
      }
      break;
    case "any":
      break;
  }

  if (spec.enum && spec.enum.length > 0) {
    const allowed = spec.enum;
    const match = allowed.some((e) =>
      typeof e === "string" && typeof val === "string"
        ? e.toLowerCase() === val.toLowerCase()
        : e === val
    );
    if (!match) {
      return `Parameter '${key}' must be one of: ${allowed.join(", ")}`;
    }
  }
  return null;
}

export const defaultCatalog = new OperationCatalog();
