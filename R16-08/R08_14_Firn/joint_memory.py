"""Constrain Editor-only allocator reservations for serial native capture.
No changes to texture resolution, sample count, shadows or mesh budgets.
"""
def configure(args):
    opts={'bucket-allocator-block-count':3,'profiler-bucket-allocator-block-count':1,
          'temp-allocator-size-preload-manager':8388608,
          'temp-allocator-size-main':8388608}
    for key,value in opts.items():
        args.extend(('-memorysetup-'+key,str(value)))
    return args
