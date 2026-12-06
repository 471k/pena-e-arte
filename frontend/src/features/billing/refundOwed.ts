/** W1 S4b (Terms 8(f)): how a refund owed after a card plan was cancelled reaches the owner. Said in the cancel dialog,
 * the toast after it, and on Billing while it's owed. */
export function refundOwedSentence(amount: string): string {
  return `Refund of ${amount} owed. We pay it by bank transfer, to an account in your studio's own name, within 14 days; our support team will contact you for the account to send it to.`;
}
