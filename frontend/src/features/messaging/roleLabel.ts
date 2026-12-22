/** "client" → "Client": the role beside a name in Messages. */
export function roleLabel(role: string): string {
  return role.charAt(0).toUpperCase() + role.slice(1);
}
