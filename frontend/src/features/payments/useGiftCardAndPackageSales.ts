import { useGetPaymentCapabilitiesQuery } from "./paymentsApi";

/**
 * Are gift cards and packages sold online (`Payments:GiftCardAndPackageSalesEnabled`, backlog C-3)?
 * Off until their payment step exists. Every menu, page and field that offers either one reads this.
 * `onSale` is true only once the server has said so; while the answer loads, when it fails and when
 * `skip` is set (a guest can't read capabilities), it is false.
 */
export function useGiftCardAndPackageSales({ skip = false }: { skip?: boolean } = {}): { onSale: boolean; isLoading: boolean } {
  const { data: capabilities, isLoading } = useGetPaymentCapabilitiesQuery(undefined, { skip });
  return { onSale: !skip && capabilities?.giftCardAndPackageSalesAvailable === true, isLoading };
}
