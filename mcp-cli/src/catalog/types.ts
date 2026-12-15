export type OperationTag = "read" | "write" | "undoable" | "visual" | "plugin";

export type ParamType =
  | "string"
  | "number"
  | "integer"
  | "boolean"
  | "array"
  | "object"
  | "vec2"
  | "vec3"
  | "vec4"
  | "indexOrName"
  | "any";

export interface ParamSpec {
  type: ParamType;
  required?: boolean;
  default?: unknown;
  enum?: readonly (string | number)[];
  description: string;
}

export interface OperationSpec {
  domain: string;
  action: string;
  summary: string;
  tags: OperationTag[];
  params: Record<string, ParamSpec>;
  example?: Record<string, unknown>;
}

export interface DomainSpec {
  name: string;
  description: string;
  operations: OperationSpec[];
}

export interface ValidationIssue {
  param: string;
  message: string;
}

export interface ValidationResult {
  valid: boolean;
  params: Record<string, unknown>;
  errors: ValidationIssue[];
}

export function op(
  domain: string,
  action: string,
  summary: string,
  tags: OperationTag[],
  params: Record<string, ParamSpec> = {},
  example?: Record<string, unknown>
): OperationSpec {
  return { domain, action, summary, tags, params, example };
}
